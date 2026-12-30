using FreeSql;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Compile;
using MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using System.Linq.Expressions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

/// <summary>
/// 图谱产物只读存储的 SQLite 契约测试：摘要计数、实体/边/断言查询与证据加载的越权/护栏剔除。
/// </summary>
public sealed class AiKnowledgeGraphQueryStoreSqliteTests : IDisposable
{
    private readonly TestSqliteDatabase _database;
    private readonly IFreeSql _fsql;
    private readonly AiKnowledgeGraphQueryStore _store;

    public AiKnowledgeGraphQueryStoreSqliteTests()
    {
        _database = new TestSqliteDatabase("ai_knowledge_graph_query_store");
        _fsql = _database.Fsql;
        new AiKnowledgeCompileEntityMappings().Apply(_fsql);
        _fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeCompileState>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeEntity>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeRelation>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeOntologyAssertion>();
        _store = new AiKnowledgeGraphQueryStore(_fsql);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task 摘要应统计就绪文档与各阶段产物并计入抽取降级()
    {
        var knowledge = await AddKnowledgeAsync(1001, "图谱库甲");
        var readyDoc = await AddDocumentAsync(knowledge.Id, 2001, "甲.md", AiKnowledgeDocumentStatus.Ready);
        var failedDoc = await AddDocumentAsync(knowledge.Id, 2002, "乙.md", AiKnowledgeDocumentStatus.Ready);
        await AddDocumentAsync(knowledge.Id, 2003, "丙.md", AiKnowledgeDocumentStatus.Pending);
        await AddDocumentAsync(9001, 2999, "他库.md", AiKnowledgeDocumentStatus.Ready);

        var skipped = AiKnowledgeCompileState.Create(knowledge.Id, readyDoc.Id);
        skipped.Id = 1;
        skipped.RequestedSeq = 1;
        skipped.TargetIndexGeneration = readyDoc.IndexGeneration;
        skipped.MarkCompleted("digest-ready", readyDoc.IndexGeneration, 1, AiKnowledgeCompileStatus.Ready,
            new AiKnowledgeCompileArtifactCounts(4, 2, 3, 2, 1, 1, GraphSkipped: true),
            new DateTime(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc));
        await _fsql.Insert(skipped).ExecuteAffrowsAsync();
        var failed = AiKnowledgeCompileState.Create(knowledge.Id, failedDoc.Id);
        failed.Id = 2;
        failed.MarkFailed(AiKnowledgeCompileErrorCodes.ModelUnavailable, "模型不可用",
            AiKnowledgeCompileStatus.Failed, null, new DateTime(2026, 11, 26, 8, 1, 0, DateTimeKind.Utc));
        await _fsql.Insert(failed).ExecuteAffrowsAsync();

        await AddEntityAsync(knowledge.Id, readyDoc.Id, 5001, "甲", "person");
        await AddEntityAsync(knowledge.Id, readyDoc.Id, 5002, "乙", "org");
        await AddRelationAsync(knowledge.Id, readyDoc.Id, 5001, 5002, "属于", 0.8);
        await AddAssertionAsync(knowledge.Id, readyDoc.Id, 5501, "甲", "任职于", "乙");

        var summary = await _store.LoadSummaryAsync(knowledge.Id, graphEnabled: true, ontologyEnabled: false);

        Assert.Equal(knowledge.Id, summary.KnowledgeId);
        Assert.True(summary.GraphEnabled);
        Assert.False(summary.OntologyEnabled);
        Assert.Equal(2, summary.DocumentCount);
        Assert.Equal(1, summary.ReadyCount);
        Assert.Equal(1, summary.FailedCount);
        Assert.Equal(2, summary.EntityCount);
        Assert.Equal(1, summary.RelationCount);
        Assert.Equal(1, summary.AssertionCount);
        Assert.Equal(1, summary.ExtractionSkippedCount);
    }

    [Fact]
    public async Task 无效知识库主键应返回零摘要()
    {
        var summary = await _store.LoadSummaryAsync(0, graphEnabled: true, ontologyEnabled: true);

        Assert.Equal(0, summary.KnowledgeId);
        Assert.Equal(0, summary.DocumentCount);
        Assert.Equal(0, summary.EntityCount);
        Assert.Equal(0, summary.ExtractionSkippedCount);
    }

    [Fact]
    public async Task 实体应按归一化名称精确匹配并受条数上限约束()
    {
        var knowledge = await AddKnowledgeAsync(1002, "图谱库乙");
        var document = await AddDocumentAsync(knowledge.Id, 2101, "乙.md", AiKnowledgeDocumentStatus.Ready);
        await AddEntityAsync(knowledge.Id, document.Id, 5101, "张三", "person", ["张三丰"]);
        await AddEntityAsync(knowledge.Id, document.Id, 5102, "张三", "org");
        await AddEntityAsync(knowledge.Id, document.Id, 5103, "李四", "person");

        // 入参为归一化名称：抽取侧已把大小写与空白差异合并，查询按归一值精确命中。
        var matched = await _store.ListEntitiesAsync(knowledge.Id, "张三", 10);

        Assert.Equal(2, matched.Count);
        Assert.Contains(matched, row => row.Type == "person" && row.Aliases.SequenceEqual(["张三丰"]));
        Assert.Contains(matched, row => row.Type == "org");

        var limited = await _store.ListEntitiesAsync(knowledge.Id, null, 2);
        Assert.Equal(2, limited.Count);
    }

    [Fact]
    public async Task 边应按端点集合匹配且可过滤关系类型()
    {
        var knowledge = await AddKnowledgeAsync(1003, "图谱库丙");
        var document = await AddDocumentAsync(knowledge.Id, 2201, "丙.md", AiKnowledgeDocumentStatus.Ready);
        await AddEntityAsync(knowledge.Id, document.Id, 5201, "甲", "person");
        await AddEntityAsync(knowledge.Id, document.Id, 5202, "乙", "org");
        await AddEntityAsync(knowledge.Id, document.Id, 5203, "丙", "location");
        await AddRelationAsync(knowledge.Id, document.Id, 5201, 5202, "任职于", 0.9, [7001]);
        await AddRelationAsync(knowledge.Id, document.Id, 5202, 5203, "位于", 0.7, [7002]);

        var edges = await _store.ListEdgesAsync(knowledge.Id, ["甲", "乙"], null, 10);

        Assert.Equal(2, edges.Count);
        Assert.All(edges, row =>
        {
            Assert.True(row.SourceEntityId == 5201 || row.TargetEntityId == 5201
                        || row.SourceEntityId == 5202 || row.TargetEntityId == 5202
                        || row.SourceEntityId == 5203 || row.TargetEntityId == 5203);
        });

        // 逐跳扩展只带前沿端点名：命中边的对端实体须由存储回查补齐，不得漏边。
        var expanded = await _store.ListEdgesAsync(knowledge.Id, ["甲"], null, 10);
        var expandedEdge = Assert.Single(expanded);
        Assert.Equal(5201, expandedEdge.SourceEntityId);
        Assert.Equal("乙", expandedEdge.TargetName);
        Assert.Equal("org", expandedEdge.TargetType);

        var filtered = await _store.ListEdgesAsync(knowledge.Id, ["甲", "乙", "丙"], "任职于", 10);
        var edge = Assert.Single(filtered);
        Assert.Equal(5201, edge.SourceEntityId);
        Assert.Equal(5202, edge.TargetEntityId);
        Assert.Equal([7001], edge.EvidenceChunkIds);

        Assert.Empty(await _store.ListEdgesAsync(knowledge.Id, [], null, 10));
        Assert.Empty(await _store.ListEdgesAsync(knowledge.Id, ["不存在"], null, 10));
    }

    [Fact]
    public async Task 断言应按主键升序返回()
    {
        var knowledge = await AddKnowledgeAsync(1004, "图谱库丁");
        var document = await AddDocumentAsync(knowledge.Id, 2301, "丁.md", AiKnowledgeDocumentStatus.Ready);
        await AddAssertionAsync(knowledge.Id, document.Id, 6002, "乙", "位于", "上海", [7102]);
        await AddAssertionAsync(knowledge.Id, document.Id, 6001, "甲", "任职于", "乙", [7101]);

        var rows = await _store.ListAssertionsAsync(knowledge.Id, 10);

        Assert.Equal([6001L, 6002L], rows.Select(row => row.Subject == "甲" ? 6001L : 6002L));
        Assert.Equal([7101], rows[0].EvidenceChunkIds);
        Assert.Single(await _store.ListAssertionsAsync(knowledge.Id, 1));
        Assert.Empty(await _store.ListAssertionsAsync(0, 10));
    }

    [Fact]
    public async Task 证据加载应剔除不可见库未就绪文档隐藏块与空正文块并计数()
    {
        var owner = new FixedAiUser(1, 100);
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, owner);
        Expression<Func<AiKnowledgeBase, bool>> visibility =
            await guard.GetVisibilityPredicateAsync(AiKnowledgeResourceAccess.ReadBit);

        var visibleKnowledge = await AddKnowledgeAsync(1005, "可见库", ownerId: 1);
        var hiddenKnowledge = await AddKnowledgeAsync(1006, "他库", ownerId: 2);
        var visibleDoc = await AddDocumentAsync(visibleKnowledge.Id, 2401, "可见.md",
            AiKnowledgeDocumentStatus.Ready, ownerId: 1);
        var pendingDoc = await AddDocumentAsync(visibleKnowledge.Id, 2402, "未就绪.md",
            AiKnowledgeDocumentStatus.Pending, ownerId: 1);
        var hiddenDoc = await AddDocumentAsync(hiddenKnowledge.Id, 2403, "他库.md",
            AiKnowledgeDocumentStatus.Ready, ownerId: 2);

        var visibleChunk = await AddChunkAsync(visibleDoc.Id, visibleKnowledge.Id, 1, "可见正文");
        var hiddenChunk = await AddChunkAsync(hiddenDoc.Id, hiddenKnowledge.Id, 1, "越权正文");
        var parentChunk = await AddChunkAsync(visibleDoc.Id, visibleKnowledge.Id, 2, "父正文",
            isVisible: false);
        var emptyChunk = await AddChunkAsync(visibleDoc.Id, visibleKnowledge.Id, 3, "",
            keywords: "关键词", semanticSource: AiKnowledgeChunk.SemanticSourceRegionDescription);
        var pendingChunk = await AddChunkAsync(pendingDoc.Id, visibleKnowledge.Id, 1, "未就绪正文");

        var batch = await _store.LoadEvidenceAsync(visibleKnowledge.Id,
            [visibleChunk.Id, hiddenChunk.Id, parentChunk.Id, emptyChunk.Id, pendingChunk.Id], visibility);

        var row = Assert.Single(batch.Rows);
        Assert.Equal(visibleChunk.Id, row.ChunkId);
        Assert.Equal("可见.md", row.FileName);
        Assert.Equal("可见库", row.KnowledgeName);
        Assert.Equal(4, batch.RemovedCount);

        // 重复/非法主键先去重再计入剔除口径，不得虚增计数。
        var deduped = await _store.LoadEvidenceAsync(visibleKnowledge.Id,
            [visibleChunk.Id, visibleChunk.Id, 0, -1], visibility);
        var dedupedRow = Assert.Single(deduped.Rows);
        Assert.Equal(visibleChunk.Id, dedupedRow.ChunkId);
        Assert.Equal(0, deduped.RemovedCount);

        var empty = await _store.LoadEvidenceAsync(visibleKnowledge.Id, [], visibility);
        Assert.Empty(empty.Rows);
        Assert.Equal(0, empty.RemovedCount);
    }

    private async Task<AiKnowledgeBase> AddKnowledgeAsync(long id, string name, long ownerId = 1)
    {
        var row = AiKnowledgeBase.Create(name, null, "embedding", ownerId, $"G{id}");
        row.Id = id;
        row.CreateDept = 100;
        await _fsql.Insert(row).ExecuteAffrowsAsync();
        return row;
    }

    private async Task<AiKnowledgeDocument> AddDocumentAsync(long knowledgeId, long documentId, string fileName,
        string status, long ownerId = 1)
    {
        var document = AiKnowledgeDocument.Create(knowledgeId, documentId * 10, fileName, "text/plain", 10, ownerId,
            $"D{documentId}");
        document.Id = documentId;
        document.Status = status;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        return document;
    }

    private async Task<AiKnowledgeChunk> AddChunkAsync(long documentId, long knowledgeId, int chunkNo, string content,
        bool isVisible = true, string? keywords = null, string? semanticSource = null)
    {
        var vector = BitConverter.GetBytes(0.25f).Concat(BitConverter.GetBytes(0.5f)).ToArray();
        var chunk = AiKnowledgeChunk.Create(documentId, knowledgeId, chunkNo, content, 2, vector,
            isVisible: isVisible, keywords: keywords, semanticSource: semanticSource);
        chunk.Id = documentId * 100 + chunkNo;
        await _fsql.Insert(chunk).ExecuteAffrowsAsync();
        return chunk;
    }

    private async Task AddEntityAsync(long knowledgeId, long documentId, long id, string name, string type,
        IReadOnlyList<string>? aliases = null)
    {
        var entity = AiKnowledgeEntity.Create(knowledgeId, documentId, name, type, aliases);
        entity.Id = id;
        await _fsql.Insert(entity).ExecuteAffrowsAsync();
    }

    private async Task AddRelationAsync(long knowledgeId, long documentId, long sourceEntityId, long targetEntityId,
        string relationType, double weight, IReadOnlyList<long>? evidenceChunkIds = null)
    {
        var relation = AiKnowledgeRelation.Create(knowledgeId, documentId, sourceEntityId, targetEntityId,
            relationType, weight, evidenceChunkIds);
        relation.Id = sourceEntityId * 10 + targetEntityId;
        await _fsql.Insert(relation).ExecuteAffrowsAsync();
    }

    private async Task AddAssertionAsync(long knowledgeId, long documentId, long id, string subject,
        string predicate, string objectValue, IReadOnlyList<long>? evidenceChunkIds = null)
    {
        var assertion = AiKnowledgeOntologyAssertion.Create(knowledgeId, documentId, subject, predicate, objectValue,
            evidenceChunkIds);
        assertion.Id = id;
        await _fsql.Insert(assertion).ExecuteAffrowsAsync();
    }
}
