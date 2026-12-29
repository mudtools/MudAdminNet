using Microsoft.Extensions.Logging.Abstractions;
using MudAdmin.Api.Contracts.Ai;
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
    private readonly AiKnowledgeCompileStore _store;
    private readonly AiKnowledgeCompileArtifactReader _artifactReader;

    public AiKnowledgeCompileStoreSqliteTests()
    {
        _database = new TestSqliteDatabase("ai_knowledge_compile_store");
        new AiKnowledgeCompileEntityMappings().Apply(_database.Fsql);
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeCompileState>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeStructureNode>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgePageIndex>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeWiki>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeEntity>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeRelation>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeOntologyAssertion>();
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeClaim>();
        _store = new AiKnowledgeCompileStore(_database.Fsql, TimeProvider.System,
            NullLogger<AiKnowledgeCompileStore>.Instance);
        _artifactReader = new AiKnowledgeCompileArtifactReader(_database.Fsql);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task 完成编译_跨批次写入全部结构节点()
    {
        var began = await _store.TryBeginAsync(100, 200, "digest-1", force: false,
            new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc));
        Assert.True(began.Accepted);

        // 201 个节点 = 两个批次（200 + 1），覆盖开放泛型插入的多批切片路径。
        var nodes = Enumerable.Range(1, 201).Select(index =>
        {
            var node = AiKnowledgeStructureNode.Create(100, 200, null, AiKnowledgeStructureNode.TypeRoot,
                $"节点{index}", 0, index, index.ToString(CultureInfo.InvariantCulture), pageNo: null);
            node.Id = 5_000 + index;
            return node;
        }).ToArray();

        await _store.CompleteAsync(100, 200, "digest-1",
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
        await _store.TryBeginAsync(100, 200, "digest-c1", force: false, now);
        var first = Claim(7001, "第一条陈述");
        await _store.CompleteAsync(100, 200, "digest-c1",
            new AiKnowledgeCompileArtifactCounts(0, 0, 0, Claims: 1), [], [], [], null, now.AddMinutes(1), [first]);

        Assert.Single(await _database.Fsql.Select<AiKnowledgeClaim>().Where(a => a.DocumentId == 200).ToListAsync());
        Assert.Equal(1, (await _store.LoadStateAsync(100, 200))!.GetArtifactCounts().Claims);

        await _store.TryBeginAsync(100, 200, "digest-c2", force: true, now.AddMinutes(2));
        await _store.CompleteAsync(100, 200, "digest-c2",
            new AiKnowledgeCompileArtifactCounts(0, 0, 0, Claims: 1), [], [], [], null, now.AddMinutes(3),
            [Claim(7002, "第二条陈述")]);

        var remaining = Assert.Single(await _database.Fsql.Select<AiKnowledgeClaim>().Where(a => a.DocumentId == 200).ToListAsync());
        Assert.Equal(7002, remaining.Id);

        await _store.PurgeAsync(100, 200);
        Assert.Empty(await _database.Fsql.Select<AiKnowledgeClaim>().Where(a => a.DocumentId == 200).ToListAsync());
        Assert.Null(await _store.LoadStateAsync(100, 200));
    }

    private static AiKnowledgeClaim Claim(long id, string statement)
    {
        var claim = AiKnowledgeClaim.Create(100, 200, 3001, statement, "原文引文", 0, 4, "exact");
        claim.Id = id;
        return claim;
    }
}
