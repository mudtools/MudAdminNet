using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Compile;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using NSubstitute;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

/// <summary>
/// 编译 LLM 缓存存储 SQLite 契约测试：按键 upsert 幂等、TTL 过期读不到、
/// 过期清理按批删除且不误删未过期行。
/// </summary>
public sealed class AiKnowledgeCompileCacheStoreSqliteTests : IDisposable
{
    private readonly TestSqliteDatabase _database;
    private readonly MutableTimeProvider _time = new(new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.Zero));
    private readonly AiKnowledgeCompileCacheStore _store;

    public AiKnowledgeCompileCacheStoreSqliteTests()
    {
        _database = new TestSqliteDatabase("ai_knowledge_compile_cache");
        new AiKnowledgeCompileEntityMappings().Apply(_database.Fsql);
        _database.Fsql.CodeFirst.SyncStructure<AiKnowledgeCompileLlmCache>();
        var sequence = 10_000L;
        var ids = Substitute.For<IIdGenerator>();
        ids.NextId().Returns(_ => Interlocked.Increment(ref sequence));
        _store = new AiKnowledgeCompileCacheStore(_database.Fsql, _time, ids);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task 同键写入应执行upsert且读取返回最新值()
    {
        var nowUtc = _time.GetUtcNow().UtcDateTime;
        await _store.SetAsync(Entry("key-1", "{\"v\":1}", nowUtc.AddDays(30)));
        Assert.Equal("{\"v\":1}", await _store.GetAsync("key-1"));

        await _store.SetAsync(Entry("key-1", "{\"v\":2}", nowUtc.AddDays(40), kind: "claim"));
        Assert.Equal("{\"v\":2}", await _store.GetAsync("key-1"));
        Assert.Equal(1, _database.Fsql.Select<AiKnowledgeCompileLlmCache>().Count());
        Assert.Null(await _store.GetAsync("  "));
    }

    [Fact]
    public async Task 过期行读取返回空且批量过期清理只删过期行()
    {
        var nowUtc = _time.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 5; i++)
        {
            await _store.SetAsync(Entry($"expired-{i}", "old", nowUtc.AddMinutes(-10)));
        }
        await _store.SetAsync(Entry("fresh-1", "new", nowUtc.AddHours(1)));
        await _store.SetAsync(Entry("fresh-2", "new", nowUtc.AddHours(2)));

        Assert.Null(await _store.GetAsync("expired-0"));
        Assert.Equal("new", await _store.GetAsync("fresh-1"));

        var removed = await _store.DeleteExpiredAsync(nowUtc, batchSize: 2);
        Assert.Equal(5, removed);
        Assert.Equal(0, _database.Fsql.Select<AiKnowledgeCompileLlmCache>().Where(a => a.ExpiresAt <= nowUtc).Count());
        Assert.Equal("new", await _store.GetAsync("fresh-1"));
        Assert.Equal("new", await _store.GetAsync("fresh-2"));
    }

    private static AiKnowledgeCompileCacheEntry Entry(string key, string json, DateTime expiresAt, string kind = "wiki")
        => new(key, kind, "model-x", "v1", json, expiresAt, InputTokens: 10, OutputTokens: 20);

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
