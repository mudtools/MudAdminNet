using System.Text.Json;
using Microsoft.Extensions.Options;
using RuoYi.Api.Contracts.Caching;
using StackExchange.Redis;

namespace RuoYi.Infrastructure.Caching;

/// <summary>Redis 连接配置（对应源 redis 配置）</summary>
public sealed class RedisOptions
{
    /// <summary>连接串（host:port[,host:port],password=...）</summary>
    public string Configuration { get; set; } = "localhost:6379,password=";

    /// <summary>数据库编号</summary>
    public int Database { get; set; }
}

/// <summary>
/// 缓存/锁/原子脚本端口的 Redis 实现（对应源 RedisUtils/Redisson）。
/// 契约位于 RuoYi.Api.Contracts.Caching，本类不向调用方暴露 IDatabase/RedisKey 等客户端类型：
/// 统一 JSON 序列化（camelCase，兼容双跑期 Java Redisson codec）只能从这里走，禁止绕过。
/// </summary>
public sealed class RedisService : ICacheStore, IDistributedLock, IAtomicScript
{
    private readonly IConnectionMultiplexer _connection;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly int _database;

    public RedisService(IConnectionMultiplexer connection, IOptions<RedisOptions> options)
    {
        _connection = connection;
        _database = options.Value.Database;
        _jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };
    }

    private IDatabase Database => _connection.GetDatabase(_database);

    // —— ICacheStore ——

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var value = await Database.StringGetAsync(key).WaitAsync(ct);
        return value.IsNullOrEmpty ? default : JsonSerializer.Deserialize<T>(value.ToString(), _jsonOptions);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value, _jsonOptions);
        return Database.StringSetAsync(key, json, ToExpiration(expiry)).WaitAsync(ct);
    }

    public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value, _jsonOptions);
        return Database.StringSetAsync(key, json, ToExpiration(expiry), When.NotExists).WaitAsync(ct);
    }

    public Task<bool> RemoveAsync(string key, CancellationToken ct = default)
        => Database.KeyDeleteAsync(key).WaitAsync(ct);

    public async Task RemoveByPatternAsync(string pattern, CancellationToken ct = default)
    {
        // SCAN 逐批匹配并删除（避免 KEYS 阻塞；对应源 CacheUtils.clear(SYS_CONFIG/SYS_DICT) 语义）
        var server = _connection.GetServer(_connection.GetEndPoints().First());
        await foreach (var key in server.KeysAsync(_database, pattern: pattern, pageSize: 200).WithCancellation(ct))
        {
            await Database.KeyDeleteAsync(key).WaitAsync(ct);
        }
    }

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
        => Database.KeyExistsAsync(key).WaitAsync(ct);

    public async Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var value = await Database.StringIncrementAsync(key).WaitAsync(ct);
        if (expiry.HasValue)
        {
            await Database.KeyExpireAsync(key, expiry.Value).WaitAsync(ct);
        }
        return value;
    }

    // —— IDistributedLock ——

    public Task<bool> LockTakeAsync(string key, string token, TimeSpan expiry, CancellationToken ct = default)
        => Database.LockTakeAsync(key, token, expiry).WaitAsync(ct);

    public Task<bool> LockReleaseAsync(string key, string token, CancellationToken ct = default)
        => Database.LockReleaseAsync(key, token).WaitAsync(ct);

    // —— IAtomicScript ——

    public async Task<long?> ExecuteAsync(string script, string[] keys, string[]? args = null, CancellationToken ct = default)
    {
        var redisKeys = keys.Select(static k => (RedisKey)k).ToArray();
        var redisArgs = (args ?? []).Select(static a => (RedisValue)a).ToArray();
        var result = await Database.ScriptEvaluateAsync(script, redisKeys, redisArgs).WaitAsync(ct);
        return result.IsNull ? null : (long)result;
    }

    /// <summary>TimeSpan? → Expiration（null = 持久化，与 SE.Redis 语义一致）</summary>
    private static Expiration ToExpiration(TimeSpan? expiry)
        => expiry is null ? Expiration.Persist : expiry.Value;
}
