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

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 知识文档只读读取器：列文档与读分段两条工具链路的过滤口径、排序与权限裁决。
/// <para>
/// 覆盖 Agentic 检索中 read_chunk/list_documents 的核心语义：ReadBit ∩ 库启用 ∩ 文档 Ready、
/// 当轮绑定集合外不分段、空绑定一律拒绝、空正文不返回、上限钳制、稳定排序与越权隔离。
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
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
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
        var hit = Assert.Single(await reader.ReadChunksWindowAsync(UserId, document.Id, [1001], 0, [KnowledgeId]));
        Assert.Equal("第一章 总则正文", hit.Content);
        Assert.Equal("第一章 总则", hit.Heading);
        Assert.Equal(3, hit.Page);
        Assert.Equal(0, hit.StartPosition);
        Assert.Equal("测试知识库", hit.KnowledgeName);
        Assert.Equal("制度.txt", hit.FileName);
        Assert.Equal($"D{document.Id}", hit.DocumentCode);

        // 空正文占位块不是可引用资料；未就绪文档与绑定外/无授权库（即使分段同号）一律读不到。
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, document.Id, [1002], 0, [KnowledgeId]));
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, pendingDocument.Id, [1003], 0, [KnowledgeId]));
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, hiddenDocument.Id, [1004], 0, [KnowledgeId]));
    }

    [Fact]
    public async Task 邻域窗口应展开合并去重并按分段号升序()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);
        var document = await AddDocumentAsync(101, KnowledgeId, "长文.txt");
        for (var i = 1; i <= 10; i++)
        {
            await AddChunkAsync(1000 + i, document.Id, KnowledgeId, i, $"第{i}段正文", (i - 1) * 10);
        }
        await AddChunkAsync(1011, document.Id, KnowledgeId, 11, "", 100, keywords: "占位");

        var reader = Reader();
        // 锚点 4 与 8，半径 2：窗口 [2,6] 与 [6,10] 重叠合并为 [2,10]，去重且按 ChunkNo 升序。
        var window = await reader.ReadChunksWindowAsync(UserId, document.Id, [1008, 1004, 1004], 2, [KnowledgeId]);
        Assert.Equal(Enumerable.Range(2, 9).ToArray(), window.Select(row => row.ChunkNo).ToArray());

        var single = await reader.ReadChunksWindowAsync(UserId, document.Id, [1001], 0, [KnowledgeId]);
        Assert.Single(single);
        Assert.Equal(1, single[0].ChunkNo);
    }

    [Fact]
    public async Task 窗口读取应过滤隐藏分段与非当前代分段()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);
        var document = await AddDocumentAsync(101, KnowledgeId, "版本.txt");
        await AddChunkAsync(1001, document.Id, KnowledgeId, 1, "当前第一段", 0);
        await AddChunkAsync(1002, document.Id, KnowledgeId, 2, "隐藏第二段", 10, isVisible: false);
        await AddChunkAsync(1003, document.Id, KnowledgeId, 3, "旧代第三段", 20, indexGeneration: 2);

        var rows = await Reader().ReadChunksWindowAsync(UserId, document.Id, [1001, 1002, 1003], 2, [KnowledgeId]);
        Assert.Single(rows);
        Assert.Equal("当前第一段", rows[0].Content);
        Assert.Equal(1001, rows[0].ChunkId);

        Assert.Empty(await Reader().ReadChunksWindowAsync(UserId, document.Id, [1002], 2, [KnowledgeId]));
        Assert.Empty(await Reader().ReadChunksWindowAsync(UserId, document.Id, [1003], 2, [KnowledgeId]));
    }

    [Fact]
    public async Task 读分段应按当轮绑定集合过滤且空绑定一律拒绝()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);
        await AddKnowledgeAsync(OtherKnowledgeId);
        await GrantReadAsync(OtherKnowledgeId);
        var ownDocument = await AddDocumentAsync(101, KnowledgeId, "自有.txt");
        await AddChunkAsync(1001, ownDocument.Id, KnowledgeId, 1, "自有正文", 0);
        var otherDocument = await AddDocumentAsync(201, OtherKnowledgeId, "他库.txt");
        await AddChunkAsync(1002, otherDocument.Id, OtherKnowledgeId, 1, "他库正文", 0);

        var reader = Reader();
        Assert.Single(await reader.ReadChunksWindowAsync(UserId, ownDocument.Id, [1001], 1, [KnowledgeId]));
        // 绑定集合为空表示本轮无可用目标：不得回退到「仅按用户权限」口径。
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, ownDocument.Id, [1001], 1, null));
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, ownDocument.Id, [1001], 1, []));
        // 用户可读但未绑定的库不可读，即使该库已授权。
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, ownDocument.Id, [1001], 1, [OtherKnowledgeId]));
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, otherDocument.Id, [1002], 1, [KnowledgeId]));
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, ownDocument.Id, [], 1, [KnowledgeId]));
    }

    [Fact]
    public async Task 非法标识应直接拒绝且不触发查询异常()
    {
        await AddKnowledgeAsync(KnowledgeId);
        await GrantReadAsync(KnowledgeId);

        var reader = Reader();

        Assert.Empty(await reader.ListVisibleDocumentsAsync(UserId, [], 20));
        Assert.Empty(await reader.ListVisibleDocumentsAsync(UserId, [0, -1], 20));
        Assert.Empty(await reader.ReadChunksWindowAsync(0, 101, [1001], 1, [KnowledgeId]));
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, 0, [1001], 1, [KnowledgeId]));
        Assert.Empty(await reader.ReadChunksWindowAsync(UserId, 101, [0], 1, [KnowledgeId]));
        Assert.Empty(await reader.ReadChunksWindowAsync(-1, 101, [1001], 1, [KnowledgeId]));
    }

    private AiKnowledgeDocumentReader Reader()
        => new(_fsql, AiKnowledgeAccessGuardFactory.Create(_fsql, new FixedAiUser(UserId)));

    private async Task<AiKnowledgeBase> AddKnowledgeAsync(long id,
        string status = AiKnowledgeStatus.Enabled, long ownerId = OwnerId)
    {
        var row = AiKnowledgeBase.Create("测试知识库", null, "embedding", ownerId, $"K{id}");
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
        int startPosition, string? heading = null, int? page = null, string? keywords = null,
        bool isVisible = true, int indexGeneration = 1)
    {
        var chunk = AiKnowledgeChunk.Create(documentId, knowledgeId, chunkNo, content, 3, Vector(),
            startPosition: startPosition, endPosition: startPosition + Math.Max(content.Length, 1),
            heading: heading, page: page, keywords: keywords,
            semanticSource: content.Length == 0 ? AiKnowledgeChunk.SemanticSourceRegionDescription : null,
            isVisible: isVisible, indexGeneration: indexGeneration);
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
