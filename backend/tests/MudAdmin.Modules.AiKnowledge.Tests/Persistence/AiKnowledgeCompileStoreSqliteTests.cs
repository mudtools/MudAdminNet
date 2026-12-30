using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Compile;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using System.Globalization;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

/// <summary>
/// 编译产物写入的 SQLite 契约测试：结构节点跨批次（单批 200）落库完整，
/// 守护开放泛型批量插入在多批切片下不丢行。
/// </summary>
public sealed class AiKnowledgeCompileStoreSqliteTests : IDisposable
{
    private readonly TestSqliteDatabase _database;
    private readonly MutableTimeProvider _clock;
    private readonly AiKnowledgeCompileStore _store;
    private readonly AiKnowledgeCompileArtifactReader _artifactReader;

    public AiKnowledgeCompileStoreSqliteTests()
    {
        _database = new TestSqliteDatabase("ai_knowledge_compile_store");
        // 使用整秒可控时钟：SQLite datetime 绑定参数只保留秒，入队与领取须落在同一秒才能通过延迟过滤。
        _clock = new MutableTimeProvider(new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc));
        new AiKnowledgeCompileEntityMappings().Apply(_database.Fsql);
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeCompileState>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeStructureNode>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgePageIndex>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeWiki>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeEntity>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeRelation>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeOntologyAssertion>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeClaim>();
        _store = new AiKnowledgeCompileStore(_database.Fsql, _clock,
            NullLogger<AiKnowledgeCompileStore>.Instance,
            new AiKnowledgeCompileLeaseStore(_database.Fsql,
                NullLogger<AiKnowledgeCompileLeaseStore>.Instance),
            new AiKnowledgeCompileArtifactWriter(_database.Fsql),
            new AiKnowledgeCompileHealthReader(_database.Fsql));
        _artifactReader = new AiKnowledgeCompileArtifactReader(_database.Fsql);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task 完成编译_跨批次写入全部结构节点()
    {
        var claim = await BeginAsync(100, 200, generation: 1);

        // 201 个节点 = 两个批次（200 + 1），覆盖开放泛型插入的多批切片路径。
        var nodes = Enumerable.Range(1, 201).Select(index =>
        {
            var node = AiKnowledgeStructureNode.Create(100, 200, null, AiKnowledgeStructureNode.TypeRoot,
                $"节点{index}", 0, index, index.ToString(CultureInfo.InvariantCulture), pageNo: null);
            node.Id = 5_000 + index;
            return node;
        }).ToArray();

        await _store.CompleteArtifactsAsync(100, 200, claim.RunToken, claim.StartedRunSeq, "digest-1", 1,
            new AiKnowledgeCompileArtifactCounts(201, 0, 0), nodes, [], [], null,
            new DateTime(2026, 12, 25, 0, 1, 0, DateTimeKind.Utc));

        var tree = await _artifactReader.LoadTreeAsync(100, 200);
        Assert.Equal(201, tree.Count);
        var state = await _store.LoadStateAsync(100, 200);
        Assert.Equal(AiKnowledgeCompileStatus.Ready, state!.Status);
    }

    [Fact]
    public async Task 完成编译应替换旧Claim且Purge清理Claim与产物()
    {
        var now = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);
        var firstClaim = await BeginAsync(100, 200, generation: 1, force: false);
        var first = Claim(7001, "第一条陈述");
        await _store.CompleteArtifactsAsync(100, 200, firstClaim.RunToken, firstClaim.StartedRunSeq,
            "digest-c1", 1, new AiKnowledgeCompileArtifactCounts(0, 0, 0, Claims: 1), [], [], [], null,
            now.AddMinutes(1), [first]);

        Assert.Single(await _database.Fsql.Select<AiKnowledgeClaim>().Where(a => a.DocumentId == 200).ToListAsync());
        Assert.Equal(1, (await _store.LoadStateAsync(100, 200))!.GetArtifactCounts().Claims);

        var secondClaim = await BeginAsync(100, 200, generation: 1, force: true);
        await _store.CompleteArtifactsAsync(100, 200, secondClaim.RunToken, secondClaim.StartedRunSeq,
            "digest-c2", 1, new AiKnowledgeCompileArtifactCounts(0, 0, 0, Claims: 1), [], [], [], null,
            now.AddMinutes(3), [Claim(7002, "第二条陈述")]);

        var remaining = Assert.Single(await _database.Fsql.Select<AiKnowledgeClaim>().Where(a => a.DocumentId == 200).ToListAsync());
        Assert.Equal(7002, remaining.Id);

        await _store.PurgeAsync(100, 200);
        Assert.Empty(await _database.Fsql.Select<AiKnowledgeClaim>().Where(a => a.DocumentId == 200).ToListAsync());
        Assert.Null(await _store.LoadStateAsync(100, 200));
    }

    private async Task<AiKnowledgeCompileClaim> BeginAsync(long knowledgeId, long documentId, int generation,
        bool force = false)
    {
        await _store.RequestAsync(new CompileEnqueueIntent(knowledgeId, documentId, generation, force));
        var claim = await _store.ClaimNextAsync("sqlite-test-owner", TimeSpan.FromMinutes(5), 5,
            _clock.GetUtcNow().UtcDateTime);
        Assert.NotNull(claim);
        return claim!;
    }

    private static AiKnowledgeClaim Claim(long id, string statement)
    {
        var claim = AiKnowledgeClaim.Create(100, 200, 3001, statement, "原文引文", 0, 4, "exact");
        claim.Id = id;
        return claim;
    }

    private sealed class MutableTimeProvider(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }
}
