using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Compile;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

/// <summary>
/// 编译周期对账的 SQLite 契约测试：补偿目标必须在 SQL 内判定，
/// 被前 <c>maxCount</c> 篇已覆盖就绪文档挡住的队尾文档也必须能被补投。
/// </summary>
public sealed class AiKnowledgeCompileReconcileSqliteTests : IDisposable
{
    private readonly TestSqliteDatabase _database;
    private readonly AiKnowledgeCompileStore _store;

    public AiKnowledgeCompileReconcileSqliteTests()
    {
        _database = new TestSqliteDatabase("ai_knowledge_compile_reconcile");
        // 与生产一致：审计 AOP 回填雪花主键，状态行才能逐条插入。
        AuditAop.Register(_database.Fsql, TimeProvider.System);
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeDocument>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeCompileState>();
        _store = new AiKnowledgeCompileStore(_database.Fsql, TimeProvider.System,
            NullLogger<AiKnowledgeCompileStore>.Instance,
            new AiKnowledgeCompileLeaseStore(_database.Fsql,
                NullLogger<AiKnowledgeCompileLeaseStore>.Instance),
            new AiKnowledgeCompileArtifactWriter(_database.Fsql),
            new AiKnowledgeCompileHealthReader(_database.Fsql));
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task 对账只补投未被有效编译行覆盖的队尾文档()
    {
        var knowledge = await AddKnowledgeAsync(compileEnabled: true);
        await AddDocumentAsync(knowledge.Id, 1001, generation: 1);
        await AddDocumentAsync(knowledge.Id, 1002, generation: 1);
        await AddDocumentAsync(knowledge.Id, 1003, generation: 1);
        await AddDocumentAsync(knowledge.Id, 1004, generation: 1);
        await AddStateAsync(knowledge.Id, 1001, AiKnowledgeCompileStatus.Ready, target: 1, artifact: 1);
        await AddStateAsync(knowledge.Id, 1002, AiKnowledgeCompileStatus.Ready, target: 1, artifact: 1);
        // 1003 从未入队、1004 上一代产物失败，二者都应在批量窗口之外仍被补投。
        await AddStateAsync(knowledge.Id, 1004, AiKnowledgeCompileStatus.Failed, target: 1, artifact: 0);

        var targets = await _store.ListReconcileTargetsAsync(2, globalCompileEnabled: false);

        Assert.Equal([1003L, 1004L], targets.Select(target => target.DocumentId));
    }

    [Fact]
    public async Task 对账过滤保留各状态行的补偿边界()
    {
        var knowledge = await AddKnowledgeAsync(compileEnabled: true);
        await AddDocumentAsync(knowledge.Id, 2001, generation: 2);
        await AddDocumentAsync(knowledge.Id, 2002, generation: 2);
        await AddDocumentAsync(knowledge.Id, 2003, generation: 2);
        await AddDocumentAsync(knowledge.Id, 2004, generation: 2);
        await AddDocumentAsync(knowledge.Id, 2005, generation: 2);
        // 目标代次仍是旧代次：需要补投。
        await AddStateAsync(knowledge.Id, 2001, AiKnowledgeCompileStatus.Ready, target: 1, artifact: 1);
        // skipped 但产物已是当前代次：无需补投。
        await AddStateAsync(knowledge.Id, 2002, AiKnowledgeCompileStatus.Skipped, target: 2, artifact: 2);
        // pending 排队中：由派发器自己消费，无需对账补登记。
        await AddStateAsync(knowledge.Id, 2003, AiKnowledgeCompileStatus.Pending, target: 2, artifact: 0);
        // failed 但产物已追平当前代次：无需补投。
        await AddStateAsync(knowledge.Id, 2004, AiKnowledgeCompileStatus.Failed, target: 2, artifact: 2);
        // compiling 在途：无需补投。
        await AddStateAsync(knowledge.Id, 2005, AiKnowledgeCompileStatus.Compiling, target: 2, artifact: 0);

        var targets = await _store.ListReconcileTargetsAsync(10, globalCompileEnabled: false);

        Assert.Equal([2001L], targets.Select(target => target.DocumentId));
    }

    [Fact]
    public async Task 对账遵循库级编译开关并回退全局默认()
    {
        var disabled = await AddKnowledgeAsync(compileEnabled: false);
        var inherited = await AddKnowledgeAsync(compileEnabled: null);
        await AddDocumentAsync(disabled.Id, 3001, generation: 1);
        await AddDocumentAsync(inherited.Id, 3002, generation: 1);

        var targets = await _store.ListReconcileTargetsAsync(10, globalCompileEnabled: true);

        Assert.Equal([3002L], targets.Select(target => target.DocumentId));
    }

    private async Task<AiKnowledgeBase> AddKnowledgeAsync(bool? compileEnabled)
    {
        var row = AiKnowledgeBase.Create("对账知识库", null, "embedding", ownerId: 7,
            $"T{Guid.NewGuid():N}");
        row.Id = Random.Shared.Next(1_000_000, 9_000_000);
        row.CompileEnabled = compileEnabled;
        row.CreateDept = 100;
        await _database.Fsql.Insert(row).ExecuteAffrowsAsync();
        return row;
    }

    private async Task<AiKnowledgeDocument> AddDocumentAsync(long knowledgeId, long id, int generation)
    {
        var document = AiKnowledgeDocument.Create(knowledgeId, id * 100, $"文档{id}.txt", "text/plain", 10, 7,
            $"T{Guid.NewGuid():N}");
        document.Id = id;
        document.Status = AiKnowledgeDocumentStatus.Ready;
        document.IndexGeneration = generation;
        await _database.Fsql.Insert(document).ExecuteAffrowsAsync();
        return document;
    }

    private async Task AddStateAsync(long knowledgeId, long documentId, string status, int target, int artifact)
    {
        var state = AiKnowledgeCompileState.Create(knowledgeId, documentId);
        state.Status = status;
        state.TargetIndexGeneration = target;
        state.ArtifactIndexGeneration = artifact;
        await _database.Fsql.Insert(state).ExecuteAffrowsAsync();
    }
}
