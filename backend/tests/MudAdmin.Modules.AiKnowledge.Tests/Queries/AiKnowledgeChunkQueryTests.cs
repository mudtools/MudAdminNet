using System.Runtime.InteropServices;

using FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;

using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.ReadModels;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Modules.AiKnowledge.Tests.Testing;
namespace MudAdmin.Modules.AiKnowledge.Tests.Queries;

/// <summary>
/// 分段查看：端到端校验"分段列表里的坐标与前缀确实能回链原文"，
/// 以及权限、关键词、页大小上限、排序白名单与"不回显向量本体"。
/// </summary>
public sealed class AiKnowledgeChunkQueryTests : IDisposable
{
    private const long KnowledgeId = 100;
    private const long DocumentId = 200;
    private const long OwnerId = 7;
    private const string ModelKey = "embedding";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_chunks_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public AiKnowledgeChunkQueryTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
            fsql.CodeFirst.SyncStructure<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 分段查看应按序号分页并让坐标与前缀可回链原文()
    {
        const string fullText = "第一章\n引言正文内容。\n1.1 背景\n背景正文内容。\n1.2 目标\n目标正文内容。";
        await SeedAsync(fullText, parentChild: false);

        var page = await HandleAsync(Query());

        Assert.Equal(3, page.Total);
        Assert.Equal([1, 2, 3], page.Rows.Select(row => row.ChunkNo).ToArray());
        Assert.All(page.Rows, row =>
        {
            Assert.True(row.HasVector);
            Assert.Equal(400, row.VectorTargetId);
            Assert.Null(row.ParentKey);
            // 坐标契约端到端：正文区间 + 前缀 == 完整喂养文本，前端据此高亮原文。
            Assert.Equal(fullText[row.StartPosition..row.EndPosition], row.Content[row.PrefixText.Length..]);
        });
    }

    [Fact]
    public async Task 分段查看应支持关键词过滤并同步收敛总数()
    {
        const string fullText = "第一章\n引言正文内容。\n1.1 背景\n背景正文内容。\n1.2 目标\n目标正文内容。";
        await SeedAsync(fullText, parentChild: false);

        var all = await HandleAsync(Query());
        var page = await HandleAsync(Query(keyword: "目标"));

        Assert.True(page.Total < all.Total, "关键词过滤必须收敛总数");
        Assert.NotEmpty(page.Rows);
        Assert.All(page.Rows, row => Assert.Contains("目标", row.Content));
    }

    [Fact]
    public async Task 分段查看默认不返回隐藏父行()
    {
        var fullText = "第一章\n" + new string('甲', 400) + "\n第二章\n" + new string('乙', 400);
        await SeedAsync(fullText, parentChild: true);
        var hiddenCount = await _fsql.Select<AiKnowledgeChunk>().Where(a => !a.IsVisible).CountAsync();
        Assert.True(hiddenCount > 0);

        var page = await HandleAsync(Query());

        var visibleCount = await _fsql.Select<AiKnowledgeChunk>().Where(a => a.IsVisible).CountAsync();
        Assert.Equal(visibleCount, page.Total);
        Assert.All(page.Rows, row => Assert.False(string.IsNullOrEmpty(row.ParentKey)));
    }

    [Fact]
    public void 分段查看契约不得回显向量本体()
    {
        var properties = typeof(AiKnowledgeChunkVo).GetProperties();

        Assert.DoesNotContain(properties, property => property.PropertyType == typeof(byte[]));
        Assert.DoesNotContain(properties, property =>
            property.Name.Contains("vector", StringComparison.OrdinalIgnoreCase) && property.Name != "HasVector"
            && property.Name != "VectorTargetId");
    }

    [Fact]
    public async Task 页大小应被限制在上限内()
    {
        await SeedManyAsync(250);

        var page = await HandleAsync(Query(pageSize: 1000));

        Assert.Equal(250, page.Total);
        Assert.Equal(200, page.Rows.Count);
        Assert.Equal(1, page.Rows.First().ChunkNo);
    }

    [Fact]
    public async Task 未指定页大小时应使用默认值()
    {
        await SeedManyAsync(250);

        var page = await HandleAsync(Query());

        Assert.Equal(250, page.Total);
        Assert.Equal(50, page.Rows.Count);
    }

    [Fact]
    public async Task 排序字段必须命中实体属性否则应报业务错误()
    {
        await SeedManyAsync(3);

        var exception = await Assert.ThrowsAsync<ServiceException>(() =>
            HandleAsync(Query(orderByColumn: "score", isAsc: "asc")));

        Assert.Equal("排序参数有误", exception.Message);
    }

    [Fact]
    public async Task 白名单内的排序字段应生效()
    {
        await SeedManyAsync(3);

        var page = await HandleAsync(Query(orderByColumn: "chunkNo", isAsc: "desc"));

        Assert.Equal([3, 2, 1], page.Rows.Select(row => row.ChunkNo).ToArray());
    }

    [Fact]
    public async Task 无读取授权的用户应被拒绝()
    {
        await SeedManyAsync(3);

        await Assert.ThrowsAsync<NotPermissionException>(() => HandleAsync(Query(), userId: 8));
    }

    [Fact]
    public async Task 资源授权读取位的用户应可查看他人知识库分段()
    {
        await SeedManyAsync(3);
        await _fsql.Insert(new MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant
        {
            ResourceType = AiKnowledgeResourceAccess.ResourceType,
            ResourceId = KnowledgeId,
            SubjectType = MudAdmin.Api.Contracts.Security.ResourceAuthorization.ResourceGrantSubjects.User,
            SubjectId = 8,
            Actions = AiKnowledgeResourceAccess.ReadBit
        }).ExecuteAffrowsAsync();

        var page = await HandleAsync(Query(), userId: 8);

        Assert.Equal(3, page.Total);
    }

    [Fact]
    public async Task 按分段主键定位应只返回该分段()
    {
        await SeedAsync("第一章\n引言正文内容。\n1.1 背景\n背景正文内容。", parentChild: false);

        var page = await HandleAsync(Query(chunkId: 1001));

        var row = Assert.Single(page.Rows);
        Assert.Equal(2, row.ChunkNo);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task 分段主键不属于本文档时应返回空()
    {
        await SeedAsync("第一章\n引言正文内容。", parentChild: false);

        var page = await HandleAsync(Query(chunkId: 999_999));

        Assert.Empty(page.Rows);
        Assert.Equal(0, page.Total);
    }

    [Fact]
    public async Task 分段查看只应返回已发布目标代次的分段()
    {
        await SeedManyAsync(3);
        // 模拟非阻断校对发布：新代次分段已落库，PublishedTargetId 仍指向旧目标
        await _fsql.Insert(AiKnowledgeChunk.Create(DocumentId, KnowledgeId, 99, "校对后新增分段", 3,
            Bytes(1, 0), 2, 500)).ExecuteAffrowsAsync();

        var page = await HandleAsync(Query());

        Assert.Equal(3, page.Total);
        Assert.DoesNotContain(page.Rows, row => row.Content.Contains("校对后"));
    }

    [Fact]
    public async Task 分段查看应支持按页码过滤()
    {
        await SeedManyAsync(3);
        await _fsql.Update<AiKnowledgeChunk>().Set(a => a.Page, 2)
            .Where(a => a.Id == 1002).ExecuteAffrowsAsync();

        var page = await HandleAsync(Query(pageNumber: 2));

        var row = Assert.Single(page.Rows);
        Assert.Equal(2, row.ChunkNo);
    }

    private static GetAiKnowledgeDocumentChunksQuery Query(string? keyword = null, int? pageSize = null,
        string? orderByColumn = null, string? isAsc = null, long? chunkId = null, int? pageNumber = null)
        => new(KnowledgeId, DocumentId,
            new PageQuery { PageNum = 1, PageSize = pageSize, OrderByColumn = orderByColumn, IsAsc = isAsc },
            keyword, chunkId, pageNumber);

    private async Task<MudAdmin.SharedKernel.Domain.PageResult<AiKnowledgeChunkVo>> HandleAsync(
        GetAiKnowledgeDocumentChunksQuery query, long userId = OwnerId)
    {
        var handler = new GetAiKnowledgeDocumentChunksQueryHandler(_fsql,
            AiKnowledgeAccessGuardFactory.Create(_fsql, new FixedAiUser(userId)));
        return await handler.Handle(query, CancellationToken.None);
    }

    private async Task SeedAsync(string fullText, bool parentChild)
    {
        await SeedKnowledgeAsync();
        var chunker = new KnowledgeChunker(Options.Create(new AiRagOptions
        {
            ChunkingStrategy = AiRagOptions.ChunkingStrategyHierarchical,
            ChunkTargetChars = 20,
            ChunkOverlapChars = 0,
            ChunkTargetTokens = 20,
            ChunkOverlapTokens = 0,
            ParentChildEnabled = parentChild,
            ParentChunkTargetChars = 120,
            ChunkCoordinateStrict = true
        }));
        var textChunks = chunker.Chunk(new ChunkRequest([], fullText));
        var chunks = textChunks.Select((chunk, index) =>
        {
            var entity = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, index + 1, chunk.Text, 3, Bytes(1, 0), 1,
                400, chunk.StartPosition, chunk.EndPosition, chunk.Heading, chunk.HeadingLevel, chunk.Page,
                chunk.Top, chunk.Left, chunk.ParentKey, chunk.IsVisible, chunk.PrefixText);
            entity.Id = 1000 + index;
            return entity;
        }).ToArray();
        await _fsql.Insert(chunks).ExecuteAffrowsAsync();
    }

    private async Task SeedManyAsync(int count)
    {
        await SeedKnowledgeAsync();
        var chunks = Enumerable.Range(1, count).Select(index =>
        {
            var entity = AiKnowledgeChunk.Create(DocumentId, KnowledgeId, index, $"分段{index}", 3, Bytes(1, 0), 1,
                400);
            entity.Id = 1000 + index;
            return entity;
        }).ToArray();
        await _fsql.Insert(chunks).ExecuteAffrowsAsync();
    }

    private async Task SeedKnowledgeAsync()
    {
        var knowledge = AiKnowledgeBase.Create("测试知识库", null, ModelKey, OwnerId, $"T{Guid.NewGuid():N}");
        knowledge.Id = KnowledgeId;
        await _fsql.Insert(knowledge).ExecuteAffrowsAsync();
        var document = AiKnowledgeDocument.Create(KnowledgeId, KnowledgeId + 1, "文件.md", "text/markdown", 10,
            OwnerId, $"T{Guid.NewGuid():N}");
        document.Id = DocumentId;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        document.PublishedTargetId = 400;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
    }

    private static byte[] Bytes(float x, float y)
        => MemoryMarshal.AsBytes(new float[] { x, y }.AsSpan()).ToArray();
}
