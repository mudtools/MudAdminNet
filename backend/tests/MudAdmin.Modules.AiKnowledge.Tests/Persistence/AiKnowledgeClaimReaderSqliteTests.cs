using FreeSql;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Compile;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;
using System.Runtime.InteropServices;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

/// <summary>
/// Claim 只读读取器 SQLite 测试：可见库/启用库/绑定集合/文档就绪/分段可见与当前代过滤，
/// 非 exact 不返回引文、ChunkNo 与主键排序、Limit 与 ChunkIds 截断口径。
/// </summary>
public sealed class AiKnowledgeClaimReaderSqliteTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DisabledKnowledgeId = 200;
    private const long UngrantedKnowledgeId = 300;
    private const long UserId = 7;

    private readonly IFreeSql _fsql;
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_claim_reader_{Guid.NewGuid():N}.db");

    public AiKnowledgeClaimReaderSqliteTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(true).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        new AiKnowledgeCompileEntityMappings().Apply(_fsql);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 查询只返回可见启用绑定库中当前代可见分段的就绪文档Claim并按ChunkNo排序()
    {
        await SeedKnowledgeAsync(KnowledgeId, AiKnowledgeStatus.Enabled, grant: true);
        await SeedKnowledgeAsync(DisabledKnowledgeId, AiKnowledgeStatus.Disabled, grant: true);
        await SeedKnowledgeAsync(UngrantedKnowledgeId, AiKnowledgeStatus.Enabled, grant: false);

        var doc = await SeedDocumentAsync(101, KnowledgeId, AiKnowledgeDocumentStatus.Ready);
        var pendingDoc = await SeedDocumentAsync(102, KnowledgeId, AiKnowledgeDocumentStatus.Pending);
        var disabledDoc = await SeedDocumentAsync(201, DisabledKnowledgeId, AiKnowledgeDocumentStatus.Ready);
        var ungrantedDoc = await SeedDocumentAsync(301, UngrantedKnowledgeId, AiKnowledgeDocumentStatus.Ready);

        await SeedChunkAsync(1002, doc.Id, KnowledgeId, 2);
        await SeedChunkAsync(1001, doc.Id, KnowledgeId, 1);
        await SeedChunkAsync(1003, doc.Id, KnowledgeId, 3, isVisible: false);
        await SeedChunkAsync(1004, doc.Id, KnowledgeId, 4, indexGeneration: 2);
        await SeedChunkAsync(1005, pendingDoc.Id, KnowledgeId, 5);
        await SeedChunkAsync(2001, disabledDoc.Id, DisabledKnowledgeId, 1);
        await SeedChunkAsync(3001, ungrantedDoc.Id, UngrantedKnowledgeId, 1);

        await SeedClaimAsync(5001, KnowledgeId, doc.Id, 1002, "第二条", exact: true);
        await SeedClaimAsync(5002, KnowledgeId, doc.Id, 1001, "第一条未核实", exact: false);
        await SeedClaimAsync(5003, KnowledgeId, doc.Id, 1003, "隐藏分段", exact: true);
        await SeedClaimAsync(5004, KnowledgeId, doc.Id, 1004, "非当前代", exact: true);
        await SeedClaimAsync(5005, KnowledgeId, pendingDoc.Id, 1005, "未就绪文档", exact: true);
        await SeedClaimAsync(5006, DisabledKnowledgeId, disabledDoc.Id, 2001, "停用库", exact: true);
        await SeedClaimAsync(5007, UngrantedKnowledgeId, ungrantedDoc.Id, 3001, "无授权库", exact: true);

        var reader = new AiKnowledgeClaimReader(_fsql, Guard());
        var rows = await reader.ListByChunksAsync(new KnowledgeClaimQuery(UserId,
            [KnowledgeId, DisabledKnowledgeId, UngrantedKnowledgeId], null,
            [1001, 1002, 1003, 1004, 1005, 2001, 3001], Limit: 50));

        Assert.Equal(2, rows.Count);
        Assert.Equal(["第一条未核实", "第二条"], rows.Select(r => r.Statement).ToArray());
        Assert.Null(rows[0].Quote);
        Assert.Equal(AiKnowledgeClaimQuoteStatus.Unverified, rows[0].QuoteStatus);
        Assert.Equal("原文引文", rows[1].Quote);

        var limited = await reader.ListByChunksAsync(new KnowledgeClaimQuery(UserId, [KnowledgeId], null, [1001, 1002], Limit: 1));
        Assert.Single(limited);
        Assert.Equal(1001, limited[0].ChunkId);

        var byDoc = await reader.ListByChunksAsync(new KnowledgeClaimQuery(UserId, [KnowledgeId], [doc.Id], [1001, 1002, 1005], Limit: 50));
        Assert.Equal(2, byDoc.Count);

        Assert.Empty(await reader.ListByChunksAsync(new KnowledgeClaimQuery(0, [KnowledgeId], null, [1001])));
        Assert.Empty(await reader.ListByChunksAsync(new KnowledgeClaimQuery(UserId, [], null, [1001])));
        Assert.Empty(await reader.ListByChunksAsync(new KnowledgeClaimQuery(UserId, [KnowledgeId], null, [])));
    }

    [Fact]
    public async Task 传入ChunkIds超过一百个时只取前一百个()
    {
        await SeedKnowledgeAsync(KnowledgeId, AiKnowledgeStatus.Enabled, grant: true);
        var doc = await SeedDocumentAsync(101, KnowledgeId, AiKnowledgeDocumentStatus.Ready);
        for (var id = 1; id <= 100; id++)
        {
            await SeedChunkAsync(id, doc.Id, KnowledgeId, id);
        }
        await SeedChunkAsync(105, doc.Id, KnowledgeId, 105);
        await SeedClaimAsync(6001, KnowledgeId, doc.Id, 105, "第一百零一个分段", exact: true);

        var requested = Enumerable.Range(1, 100).Select(i => (long)i).Append(105L).ToArray();
        var reader = new AiKnowledgeClaimReader(_fsql, Guard());
        var rows = await reader.ListByChunksAsync(new KnowledgeClaimQuery(UserId, [KnowledgeId], null, requested, Limit: 200));

        Assert.Empty(rows);
    }

    private AiKnowledgeAccessGuard Guard()
        => AiKnowledgeAccessGuardFactory.Create(_fsql, new FixedAiUser(UserId));

    private async Task SeedKnowledgeAsync(long id, string status, bool grant)
    {
        var row = AiKnowledgeBase.Create("知识库" + id, null, "embedding", 999, $"K{id}");
        row.Id = id;
        row.Status = status;
        row.CreateDept = 100;
        await _fsql.Insert(row).ExecuteAffrowsAsync();
        if (grant)
        {
            await _fsql.Insert(new ResourceGrant
            {
                Id = id,
                ResourceType = AiKnowledgeResourceAccess.ResourceType,
                ResourceId = id,
                SubjectType = ResourceGrantSubjects.User,
                SubjectId = UserId,
                Actions = AiKnowledgeResourceAccess.QueryBit | AiKnowledgeResourceAccess.ReadBit
            }).ExecuteAffrowsAsync();
        }
    }

    private async Task<AiKnowledgeDocument> SeedDocumentAsync(long id, long knowledgeId, string status)
    {
        var doc = AiKnowledgeDocument.Create(knowledgeId, id + 10_000, $"文档{id}.txt", "text/plain", 10, 999, $"D{id}");
        doc.Id = id;
        doc.Status = status;
        doc.IndexGeneration = 1;
        await _fsql.Insert(doc).ExecuteAffrowsAsync();
        return doc;
    }

    private async Task SeedChunkAsync(long id, long documentId, long knowledgeId, int chunkNo,
        bool isVisible = true, int indexGeneration = 1)
    {
        var bytes = MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray();
        var chunk = AiKnowledgeChunk.Create(documentId, knowledgeId, chunkNo, $"正文{chunkNo}", 2, bytes,
            isVisible: isVisible, indexGeneration: indexGeneration);
        chunk.Id = id;
        await _fsql.Insert(chunk).ExecuteAffrowsAsync();
    }

    private async Task SeedClaimAsync(long id, long knowledgeId, long documentId, long chunkId, string statement,
        bool exact)
    {
        var claim = AiKnowledgeClaim.Create(knowledgeId, documentId, chunkId, statement,
            exact ? "原文引文" : null, exact ? 0 : null, exact ? 4 : null,
            exact ? AiKnowledgeClaimQuoteStatus.Exact : AiKnowledgeClaimQuoteStatus.Unverified);
        claim.Id = id;
        await _fsql.Insert(claim).ExecuteAffrowsAsync();
    }
}
