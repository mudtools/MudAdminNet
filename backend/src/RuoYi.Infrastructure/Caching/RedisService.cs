using System.Text.Json;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace RuoYi.Infrastructure.Caching;

/// <summary>Redis 连接配置（对应源 redis 配置；双跑期 key 前缀隔离共享会话除外）</summary>
public sealed class RedisOptions
{
    /// <summary>连接串（host:port[,host:port],password=...）</summary>
    public string Configuration { get; set; } = "localhost:6379,password=";

    /// <summary>数据库编号</summary>
    public int Database { get; set; }

    /// <summary>key 统一前缀（隔离；共享会话（Authorization:login:token:*）不加前缀）</summary>
    public string KeyPrefix { get; set; } = string.Empty;
}

/// <summary>
/// Redis 服务（StackExchange.Redis 封装；对应源 RedisUtils/Redisson）。
/// 接口抽象位于 RuoYi.Api.Contracts.Caching（打破反向依赖），此处仅提供实现。
/// 序列化：内部 JSON（camelCase，兼容双跑期与 Java Redisson codec 的可读性验证，docs §0.4）。
/// </summary>
public sealed class RedisService : RuoYi.Api.Contracts.Caching.IRedisService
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

    public IDatabase Database => _connection.GetDatabase(_database);

    /// <summary>TimeSpan? → Expiration（null = 持久化，与 SE.Redis 2.x 语义一致）</summary>
    private static Expiration ToExpiration(TimeSpan? expiry)
        => expiry is null ? Expiration.Persist : expiry.Value;

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var value = await Database.StringGetAsync(key).WaitAsync(ct);
        if (value.IsNullOrEmpty)
        {
            return default;
        }
        return JsonSerializer.Deserialize<T>(value.ToString(), _jsonOptions);
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value, _jsonOptions);
        await Database.StringSetAsync(key, json, ToExpiration(expiry)).WaitAsync(ct);
    }

    public async Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value, _jsonOptions);
        return await Database.StringSetAsync(key, json, ToExpiration(expiry), When.NotExists).WaitAsync(ct);
    }

    public async Task<bool> RemoveAsync(string key, CancellationToken ct = default)
        => await Database.KeyDeleteAsync(key).WaitAsync(ct);

    public async Task<bool> ExistsAsync(string key, CancellationToken ct = default)
        => await Database.KeyExistsAsync(key).WaitAsync(ct);

    public async Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var value = await Database.StringIncrementAsync(key).WaitAsync(ct);
        if (expiry.HasValue)
        {
            await Database.KeyExpireAsync(key, expiry.Value).WaitAsync(ct);
        }
        return value;
    }

    public Task<bool> LockTakeAsync(string key, string token, TimeSpan expiry)
        => Database.LockTakeAsync(key, token, expiry);

    public Task<bool> LockReleaseAsync(string key, string token)
        => Database.LockReleaseAsync(key, token);

    public async Task<object?> ExecuteLuaAsync(string script, RedisKey[] keys, RedisValue[]? values = null)
        => await Database.ScriptEvaluateAsync(script, keys, values ?? []).WaitAsync(CancellationToken.None);
}