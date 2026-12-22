using System.Runtime.InteropServices;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 知识文档只读读取器：列文档、读分段与大纲三条工具链路的过滤口径、排序与权限裁决。
/// <para>
/// 覆盖 Agentic 检索中 read_chunk/list_documents/get_document_outline 的核心语义：
/// ReadBit ∩ 库启用 ∩ 文档 Ready、空正文不返回、上限钳制、稳定排序与越权隔离。
/// </para>
/// </summary>
public sealed class AiKnowledgeDocumentReaderTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long OtherKnowledgeId = 200;
    private const long OwnerId = 999;
    private const long UserId = 7;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(),
        $"mudadmin_ai_document_reader_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public AiKnowledgeDocumentReaderTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeRow>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
            fsql.CodeFirst.SyncStructure<ResourceGrant>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        // 与生产一致：逻辑删除全局过滤器，验证软删库/文档不会漏进只读投影。
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 列可见文档应过滤未就绪与停用库并按索引时间倒序()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);

        // 主键顺序故意与索引时间相反：旧文档分配更大主键，验证 IndexedAt 才是主排序键。
        var old = await AddDocumentAsync(104, KnowledgeId, "旧文档.txt",
            indexedAt: new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc));
        var mid = await AddDocumentAsync(101, KnowledgeId, "中文档.txt",
            indexedAt: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), chunkCount: 3);
        var newest = await AddDocumentAsync(105, KnowledgeId, "新文档.txt",
            indexedAt: new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        await AddDocumentAsync(106, KnowledgeId, "待索引.txt",
            status: AiKnowledgeDocumentStatus.Pending,
            indexedAt: new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));

        await AddKnowledgeAsync(OtherKnowledgeId, status: AiKnowledgeStatus.Disabled);
        await GrantReadAsync(OtherKnowledgeId);
        await AddDocumentAsync(103, OtherKnowledgeId, "停用库文档.txt");

        var rows = await Reader().ListVisibleDocumentsAsync(UserId, [KnowledgeId, OtherKnowledgeId], 20);

        Assert.Equal(new long[] { newest.Id, mid.Id, old.Id },
            rows.Select(row => row.DocumentId).ToArray());
        var detail = rows.Single(row => row.DocumentId == mid.Id);
        Assert.Equal("中文档.txt", detail.FileName);
        Assert.Equal($"D{mid.Id}", detail.DocumentCode);
        Assert.Equal(3, detail.ChunkCount);
        Assert.Equal(mid.IndexedAt, detail.IndexedAtUtc);
    }

    [Fact]
    public async Task 列可见文档上限应钳制到二十条且下限至少一条()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);
        var baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var index = 1; index <= 25; index++)
        {
            await AddDocumentAsync(index, KnowledgeId, $"文档{index}.txt", indexedAt: baseTime.AddMinutes(index));
        }

        var reader = Reader();
        var clamped = await reader.ListVisibleDocumentsAsync(UserId, [KnowledgeId], 100);
        Assert.Equal(20, clamped.Count);
        Assert.Equal(Enumerable.Range(6, 20).Reverse().Select(index => (long)index).ToArray(),
            clamped.Select(row => row.DocumentId).ToArray());

        var lowerBound = await reader.ListVisibleDocumentsAsync(UserId, [KnowledgeId], -5);
        Assert.Single(lowerBound);
        Assert.Equal(25, lowerBound[0].DocumentId);
    }

    [Fact]
    public async Task 读分段应过滤空正文未就绪与无权限库()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);
        var document = await AddDocumentAsync(101, KnowledgeId, "制度.txt");
        await AddChunkAsync(1001, document.Id, KnowledgeId, 1, "第一章 总则正文", 0, heading: "第一章 总则", page: 3);
        await AddChunkAsync(1002, document.Id, KnowledgeId, 2, "", 100, keywords: "占位");

        var pendingDocument = await AddDocumentAsync(102, KnowledgeId, "待索引.txt",
            status: AiKnowledgeDocumentStatus.Pending);
        await AddChunkAsync(1003, pendingDocument.Id, KnowledgeId, 1, "待定正文", 0);

        await AddKnowledgeAsync(OtherKnowledgeId);
        var hiddenDocument = await AddDocumentAsync(201, OtherKnowledgeId, "越权库文档.txt");
        await AddChunkAsync(1004, hiddenDocument.Id, OtherKnowledgeId, 1, "越权正文", 0);

        var reader = Reader();
        var hit = await reader.ReadChunkAsync(UserId, document.Id, 1001);
        Assert.NotNull(hit);
        Assert.Equal("第一章 总则正文", hit!.Content);
        Assert.Equal("第一章 总则", hit.Heading);
        Assert.Equal(3, hit.Page);
        Assert.Equal(0, hit.StartPosition);
        Assert.Equal("测试知识库", hit.KnowledgeName);
        Assert.Equal("制度.txt", hit.FileName);
        Assert.Equal($"D{document.Id}", hit.DocumentCode);

        // 空正文占位块不是可引用资料；未就绪文档与无授权库（即使分段同号）一律读不到。
        Assert.Null(await reader.ReadChunkAsync(UserId, document.Id, 1002));
        Assert.Null(await reader.ReadChunkAsync(UserId, pendingDocument.Id, 1003));
        Assert.Null(await reader.ReadChunkAsync(UserId, hiddenDocument.Id, 1004));
    }

    [Fact]
    public async Task 大纲应只派生就绪文档的有正文分段并按位置排序()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);
        var document = await AddDocumentAsync(101, KnowledgeId, "制度.txt");
        await AddChunkAsync(1001, document.Id, KnowledgeId, 1, "第一章正文", 100, heading: "第一章", page: 1);
        await AddChunkAsync(1002, document.Id, KnowledgeId, 2, "", 200, keywords: "占位");
        await AddChunkAsync(1003, document.Id, KnowledgeId, 3, "第三章正文", 300, heading: "第三章", page: 2);

        var pendingDocument = await AddDocumentAsync(102, KnowledgeId, "待索引.txt",
            status: AiKnowledgeDocumentStatus.Pending);
        await AddChunkAsync(1004, pendingDocument.Id, KnowledgeId, 1, "待定正文", 50);

        var entries = await Reader().GetOutlineAsync(UserId, document.Id);

        Assert.Equal(2, entries.Count);
        Assert.Equal(1, entries[0].ChunkNo);
        Assert.Equal("第一章", entries[0].Heading);
        Assert.Equal(1, entries[0].Page);
        Assert.Equal(3, entries[1].ChunkNo);
        Assert.Equal("第三章", entries[1].Heading);
        Assert.Equal(2, entries[1].Page);
    }

    [Fact]
    public async Task 大纲应拒绝未授权文档且条目数不超过二百()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);
        var document = await AddDocumentAsync(101, KnowledgeId, "长文档.txt");
        for (var index = 1; index <= 210; index++)
        {
            await AddChunkAsync(1000 + index, document.Id, KnowledgeId, index, $"第{index}段正文", index - 1,
                heading: $"H{index}");
        }

        await AddKnowledgeAsync(OtherKnowledgeId);
        var hiddenDocument = await AddDocumentAsync(201, OtherKnowledgeId, "越权库文档.txt");
        await AddChunkAsync(9999, hiddenDocument.Id, OtherKnowledgeId, 1, "越权正文", 0);

        var reader = Reader();
        var entries = await reader.GetOutlineAsync(UserId, document.Id);
        Assert.Equal(200, entries.Count);
        Assert.Equal(0, entries[0].StartPosition);
        Assert.Equal(199, entries[^1].StartPosition);
        Assert.Equal(200, entries[^1].ChunkNo);

        Assert.Empty(await reader.GetOutlineAsync(UserId, hiddenDocument.Id));
    }

    [Fact]
    public async Task 非法标识应直接拒绝且不触发查询异常()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);

        var reader = Reader();

        Assert.Empty(await reader.ListVisibleDocumentsAsync(UserId, [], 20));
        Assert.Empty(await reader.ListVisibleDocumentsAsync(UserId, [0, -1], 20));
        Assert.Null(await reader.ReadChunkAsync(0, 101, 1001));
        Assert.Null(await reader.ReadChunkAsync(UserId, 0, 1001));
        Assert.Null(await reader.ReadChunkAsync(UserId, 101, 0));
        Assert.Null(await reader.ReadChunkAsync(-1, 101, 1001));
        Assert.Empty(await reader.GetOutlineAsync(0, 101));
        Assert.Empty(await reader.GetOutlineAsync(UserId, 0));
        Assert.Empty(await reader.GetOutlineAsync(-1, 101));
    }

    private AiKnowledgeDocumentReader Reader()
        => new(_fsql, AiKnowledgeAccessGuardFactory.Create(_fsql, new FixedAiUser(UserId)));

    private async Task<AiKnowledgeRow> AddKnowledgeAsync(long id,
        string status = AiKnowledgeStatus.Enabled, long ownerId = OwnerId)
    {
        var row = AiKnowledgeRow.Create("测试知识库", null, "embedding", ownerId, $"K{id}");
        row.Id = id;
        row.Status = status;
        row.CreateDept = 100;
        await _fsql.Insert(row).ExecuteAffrowsAsync();
        return row;
    }

    private async Task<AiKnowledgeDocument> AddDocumentAsync(long id, long knowledgeId, string fileName,
        string status = AiKnowledgeDocumentStatus.Ready, DateTime? indexedAt = null, int chunkCount = 1)
    {
        var document = AiKnowledgeDocument.Create(knowledgeId, id + 10_000, fileName, "text/plain", 10,
            OwnerId, $"D{id}");
        document.Id = id;
        document.Status = status;
        document.IndexedAt = indexedAt ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        document.ChunkCount = chunkCount;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        return document;
    }

    private async Task AddChunkAsync(long id, long documentId, long knowledgeId, int chunkNo, string content,
        int startPosition, string? heading = null, int? page = null, string? keywords = null)
    {
        var chunk = AiKnowledgeChunk.Create(documentId, knowledgeId, chunkNo, content, 3, Vector(),
            startPosition: startPosition, endPosition: startPosition + Math.Max(content.Length, 1),
            heading: heading, page: page, keywords: keywords,
            semanticSource: content.Length == 0 ? AiKnowledgeChunk.SemanticSourceRegionDescription : null);
        chunk.Id = id;
        await _fsql.Insert(chunk).ExecuteAffrowsAsync();
    }

    private async Task GrantReadAsync(long knowledgeId, long userId = UserId)
        => await _fsql.Insert(new ResourceGrant
        {
            Id = knowledgeId,
            ResourceType = AiKnowledgeResourceAccess.ResourceType,
            ResourceId = knowledgeId,
            SubjectType = ResourceGrantSubjects.User,
            SubjectId = userId,
            Actions = AiKnowledgeResourceAccess.QueryBit | AiKnowledgeResourceAccess.ReadBit
        }).ExecuteAffrowsAsync();

    private static byte[] Vector()
        => MemoryMarshal.AsBytes(new float[] { 1, 0 }.AsSpan()).ToArray();
}
