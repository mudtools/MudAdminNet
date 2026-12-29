using FreeSql;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval.Navigation;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Compile;
using MudAdmin.Modules.AiKnowledge.Persistence.Retrieval;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Retrieval;

/// <summary>
/// 图谱只读读取的可见性测试：未授权直接拒绝、未启用/未编译可读回退、
/// 邻接遍历与本体检索只返回可见证据，越权命中计入作用域违规指标。
/// </summary>
public sealed class KnowledgeGraphReaderScopeTests : IDisposable
{
    private readonly TestSqliteDatabase _database;
    private readonly IFreeSql _fsql;

    public KnowledgeGraphReaderScopeTests()
    {
        _database = new TestSqliteDatabase("knowledge_graph_reader");
        _fsql = _database.Fsql;
        new AiKnowledgeCompileEntityMappings().Apply(_fsql);
        _fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeChunk>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeEntity>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeRelation>();
        _fsql.CodeFirst.SyncStructure<AiKnowledgeOntologyAssertion>();
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task 未授权用户的图谱遍历与本体检索应被拒绝()
    {
        var knowledge = await AddKnowledgeAsync(1001, "图谱库", ownerId: 1);
        knowledge.ChangeGraphEnabled(true);
        knowledge.ChangeOntologyEnabled(true);
        var reader = CreateReader(knowledge, new FixedAiUser(2, 100));

        await Assert.ThrowsAsync<NotPermissionException>(() =>
            reader.ExploreAsync(new KnowledgeGraphQuery(2, knowledge.Id, "甲", null, 1)));
        await Assert.ThrowsAsync<NotPermissionException>(() =>
            reader.TraverseAsync(new KnowledgeOntologyQuery(2, knowledge.Id, "甲", null, null)));
    }

    [Fact]
    public async Task 未启用图谱与本体应回退为未编译状态()
    {
        var knowledge = await AddKnowledgeAsync(1002, "未开启库", ownerId: 1);
        var reader = CreateReader(knowledge, new FixedAiUser(1, 100));

        var explore = await reader.ExploreAsync(new KnowledgeGraphQuery(1, knowledge.Id, "甲", null, 1));
        Assert.False(explore.Compiled);
        Assert.Equal("not_enabled", explore.Status);
        Assert.Empty(explore.Entities);
        Assert.Empty(explore.Evidence);

        var ontology = await reader.TraverseAsync(new KnowledgeOntologyQuery(1, knowledge.Id, "甲", null, null));
        Assert.False(ontology.Compiled);
        Assert.Equal("not_enabled", ontology.Status);
        Assert.Empty(ontology.Assertions);
    }

    [Fact]
    public async Task 已启用但尚无产物应回退为未编译状态()
    {
        var knowledge = await AddKnowledgeAsync(1003, "空产物库", ownerId: 1);
        knowledge.ChangeGraphEnabled(true);
        knowledge.ChangeOntologyEnabled(true);
        var reader = CreateReader(knowledge, new FixedAiUser(1, 100));

        var explore = await reader.ExploreAsync(new KnowledgeGraphQuery(1, knowledge.Id, "甲", null, 1));
        Assert.False(explore.Compiled);
        Assert.Equal("not_compiled", explore.Status);

        var ontology = await reader.TraverseAsync(new KnowledgeOntologyQuery(1, knowledge.Id, "甲", null, null));
        Assert.False(ontology.Compiled);
        Assert.Equal("not_compiled", ontology.Status);
    }

    [Fact]
    public async Task 停用库的图谱与本体产物不得透出()
    {
        var knowledge = await AddKnowledgeAsync(1008, "停用库", ownerId: 1,
            status: AiKnowledgeStatus.Disabled);
        knowledge.ChangeGraphEnabled(true);
        knowledge.ChangeOntologyEnabled(true);
        var reader = CreateReader(knowledge, new FixedAiUser(1, 100));

        var explore = await reader.ExploreAsync(new KnowledgeGraphQuery(1, knowledge.Id, "甲", null, 1));
        Assert.False(explore.Compiled);
        Assert.Equal("not_compiled", explore.Status);
        Assert.Equal("知识库不可用", explore.Message);

        var ontology = await reader.TraverseAsync(
            new KnowledgeOntologyQuery(1, knowledge.Id, "甲", null, null));
        Assert.False(ontology.Compiled);
        Assert.Equal("not_compiled", ontology.Status);
        Assert.Equal("知识库不可用", ontology.Message);
    }

    [Fact]
    public async Task 邻接遍历应聚合跨文档实体边且仅返回可见证据并计入越权剔除()
    {
        using var metrics = new AiKnowledgeMetricsRecorder();
        var violationInstrument = "retrieval.scope.violation.count";

        var visibleKnowledge = await AddKnowledgeAsync(1004, "可见库", ownerId: 1);
        visibleKnowledge.ChangeGraphEnabled(true);
        var visibleDoc = await AddDocumentAsync(visibleKnowledge.Id, 2001, "可见.md",
            AiKnowledgeDocumentStatus.Ready, ownerId: 1);
        var visibleChunk = await AddChunkAsync(visibleDoc.Id, visibleKnowledge.Id, 1, "可见正文");
        await AddEntityAsync(visibleKnowledge.Id, visibleDoc.Id, 5001, "甲", "person");
        await AddEntityAsync(visibleKnowledge.Id, visibleDoc.Id, 5002, "乙", "org");

        // 他库证据行：遍历聚合到边后，证据加载必须按可见性剔除且不得外泄。
        var hiddenKnowledge = await AddKnowledgeAsync(1005, "他库", ownerId: 2);
        var hiddenDoc = await AddDocumentAsync(hiddenKnowledge.Id, 2002, "他库.md",
            AiKnowledgeDocumentStatus.Ready, ownerId: 2);
        var hiddenChunk = await AddChunkAsync(hiddenDoc.Id, hiddenKnowledge.Id, 1, "越权正文");

        var relation = AiKnowledgeRelation.Create(visibleKnowledge.Id, visibleDoc.Id, 5001, 5002,
            "任职于", 0.9, [visibleChunk.Id, hiddenChunk.Id]);
        relation.Id = 8001;
        await _fsql.Insert(relation).ExecuteAffrowsAsync();

        var reader = CreateReader(visibleKnowledge, new FixedAiUser(1, 100));
        var before = metrics.Counters.Where(item => item.Instrument == violationInstrument)
            .Sum(item => item.Value);

        var result = await reader.ExploreAsync(new KnowledgeGraphQuery(1, visibleKnowledge.Id, "甲", null, 1));

        Assert.True(result.Compiled);
        Assert.Equal("ok", result.Status);
        Assert.Contains(result.Entities, entity => entity.Name == "甲" && entity.Type == "person");
        Assert.Contains(result.Entities, entity => entity.Name == "乙" && entity.Type == "org");
        Assert.Single(result.Edges);
        var evidence = Assert.Single(result.Evidence);
        Assert.Equal(visibleChunk.Id, evidence.ChunkId);
        Assert.Equal("可见.md", evidence.FileName);

        var after = metrics.Counters.Where(item => item.Instrument == violationInstrument)
            .Sum(item => item.Value);
        Assert.True(after >= before + 1, $"越权剔除应计入 {violationInstrument}：before={before}, after={after}");
    }

    [Fact]
    public async Task 本体检索应按三元组匹配并剔除越权证据()
    {
        using var metrics = new AiKnowledgeMetricsRecorder();
        var violationInstrument = "retrieval.scope.violation.count";

        var visibleKnowledge = await AddKnowledgeAsync(1006, "本体库", ownerId: 1);
        visibleKnowledge.ChangeOntologyEnabled(true);
        var visibleDoc = await AddDocumentAsync(visibleKnowledge.Id, 2003, "本体.md",
            AiKnowledgeDocumentStatus.Ready, ownerId: 1);
        var visibleChunk = await AddChunkAsync(visibleDoc.Id, visibleKnowledge.Id, 1, "可见正文");
        var hiddenKnowledge = await AddKnowledgeAsync(1007, "他库", ownerId: 2);
        var hiddenDoc = await AddDocumentAsync(hiddenKnowledge.Id, 2004, "他库.md",
            AiKnowledgeDocumentStatus.Ready, ownerId: 2);
        var hiddenChunk = await AddChunkAsync(hiddenDoc.Id, hiddenKnowledge.Id, 1, "越权正文");

        await AddAssertionAsync(visibleKnowledge.Id, visibleDoc.Id, 6001, "甲", "任职于", "乙",
            [visibleChunk.Id, hiddenChunk.Id]);

        var reader = CreateReader(visibleKnowledge, new FixedAiUser(1, 100));
        var before = metrics.Counters.Where(item => item.Instrument == violationInstrument)
            .Sum(item => item.Value);

        var result = await reader.TraverseAsync(new KnowledgeOntologyQuery(1, visibleKnowledge.Id, "甲", null, null));

        Assert.True(result.Compiled);
        var assertion = Assert.Single(result.Assertions);
        Assert.Equal(("甲", "任职于", "乙"), (assertion.Subject, assertion.Predicate, assertion.ObjectValue));
        var evidence = Assert.Single(assertion.Evidence);
        Assert.Equal(visibleChunk.Id, evidence.ChunkId);

        var after = metrics.Counters.Where(item => item.Instrument == violationInstrument)
            .Sum(item => item.Value);
        Assert.True(after >= before + 1, $"越权剔除应计入 {violationInstrument}：before={before}, after={after}");
    }

    private KnowledgeGraphReader CreateReader(AiKnowledgeBase knowledge, ICurrentUser user)
    {
        var graphStore = new AiKnowledgeGraphQueryStore(_fsql);
        var knowledgeStore = Substitute.For<IAiKnowledgeStore>();
        knowledgeStore.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiKnowledgeBase?>(knowledge));
        var guard = AiKnowledgeAccessGuardFactory.Create(_fsql, user);
        return new KnowledgeGraphReader(graphStore, knowledgeStore, guard,
            Options.Create(new AiRagOptions()), NullLogger<KnowledgeGraphReader>.Instance);
    }

    private async Task<AiKnowledgeBase> AddKnowledgeAsync(long id, string name, long ownerId,
        string status = AiKnowledgeStatus.Enabled)
    {
        var row = AiKnowledgeBase.Create(name, null, "embedding", ownerId, $"G{id}");
        row.Id = id;
        row.Status = status;
        row.CreateDept = 100;
        await _fsql.Insert(row).ExecuteAffrowsAsync();
        return row;
    }

    private async Task<AiKnowledgeDocument> AddDocumentAsync(long knowledgeId, long documentId, string fileName,
        string status, long ownerId)
    {
        var document = AiKnowledgeDocument.Create(knowledgeId, documentId * 10, fileName, "text/plain", 10, ownerId,
            $"D{documentId}");
        document.Id = documentId;
        document.Status = status;
        await _fsql.Insert(document).ExecuteAffrowsAsync();
        return document;
    }

    private async Task<AiKnowledgeChunk> AddChunkAsync(long documentId, long knowledgeId, int chunkNo, string content)
    {
        var vector = BitConverter.GetBytes(0.25f).Concat(BitConverter.GetBytes(0.5f)).ToArray();
        var chunk = AiKnowledgeChunk.Create(documentId, knowledgeId, chunkNo, content, 2, vector);
        chunk.Id = documentId * 100 + chunkNo;
        await _fsql.Insert(chunk).ExecuteAffrowsAsync();
        return chunk;
    }

    private async Task AddEntityAsync(long knowledgeId, long documentId, long id, string name, string type)
    {
        var entity = AiKnowledgeEntity.Create(knowledgeId, documentId, name, type);
        entity.Id = id;
        await _fsql.Insert(entity).ExecuteAffrowsAsync();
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
