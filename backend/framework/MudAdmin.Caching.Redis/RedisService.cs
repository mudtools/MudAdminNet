using System.Globalization;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.SharedKernel.Serialization;

using StackExchange.Redis;

namespace MudAdmin.Caching.Redis;

/// <summary>
/// 缓存/锁/原子脚本端口的 Redis 实现。
/// 契约位于 MudAdmin.Api.Contracts.Caching，本类不向调用方暴露 IDatabase/RedisKey 等客户端类型：
/// 统一 JSON 序列化（camelCase，兼容双跑期 Java Redisson codec）只能从这里走，禁止绕过。
/// </summary>
public sealed partial class RedisService : ICacheStore, IDistributedLock, IAtomicScript
{
    /// <summary>单次批量命令上限（MGET/SET pipeline 一致），避免超大单条命令</summary>
    private const int BatchChunkSize = 500;

    private readonly IConnectionMultiplexer _connection;
    private readonly IOptionsMonitor<RedisOptions> _options;
    private readonly ILogger _logger;

    public RedisService(IConnectionMultiplexer connection, IOptionsMonitor<RedisOptions> options,
        ILogger<RedisService> logger)
    {
        _connection = connection;
        // 库号按调用读取当前配置：安装向导改写 Redis:Database 并热替换连接后，无需重启即落新库
        _options = options;
        _logger = logger;
    }

    private IDatabase Database => LazyConnection.GetDatabase(_connection, _options.CurrentValue.Database);

    // ICacheStore

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var value = await Database.StringGetAsync(key).WaitAsync(ct);
        return value.IsNullOrEmpty ? default : JsonSerializer.Deserialize<T>(value.ToString(), JsonDefaults.Web);
    }

    public async Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, T>(keys.Count, StringComparer.Ordinal);
        if (keys.Count == 0)
        {
            return result;
        }

        foreach (var chunk in keys.Chunk(BatchChunkSize))
        {
            var redisKeys = chunk.Select(static key => (RedisKey)key).ToArray();
            var values = await Database.StringGetAsync(redisKeys).WaitAsync(ct);
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i].IsNullOrEmpty)
                {
                    continue;
                }

                try
                {
                    result[chunk[i]] = JsonSerializer.Deserialize<T>(values[i].ToString(), JsonDefaults.Web)!;
                }
                catch (JsonException ex)
                {
                    // 单个键损坏不拖垮整批：跳过并按未命中处理
                    LogCorruptValue(chunk[i], ex);
                }
            }
        }

        return result;
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value, JsonDefaults.Web);
        // 直接走 TimeSpan? 重载（3 参会绑定到 Expiration 版本）：null = 不带过期（SET 清除既有 TTL，等效持久化）
        return Database.StringSetAsync(key, json, expiry, When.Always).WaitAsync(ct);
    }

    public async Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
        CancellationToken ct = default)
    {
        if (values.Count == 0)
        {
            return;
        }

        foreach (var chunk in values.Chunk(BatchChunkSize))
        {
            var batch = Database.CreateBatch();
            var writes = new Task[chunk.Length];
            for (var i = 0; i < chunk.Length; i++)
            {
                var json = JsonSerializer.Serialize(chunk[i].Value, JsonDefaults.Web);
                writes[i] = batch.StringSetAsync(chunk[i].Key, json, expiry, When.Always);
            }
            batch.Execute();
            await Task.WhenAll(writes).WaitAsync(ct);
        }
    }

    public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value, JsonDefaults.Web);
        return Database.StringSetAsync(key, json, expiry, When.NotExists).WaitAsync(ct);
    }

    public Task<bool> RemoveAsync(string key, CancellationToken ct = default)
        => Database.KeyDeleteAsync(key).WaitAsync(ct);

    public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default)
    {
        // SCAN 分页 + 批量删除（与监控端口共用 RedisKeyScan，避免逐键 RTT 与大库 KEYS 阻塞）
        var (server, databaseIndex) = LazyConnection.GetServerTarget(_connection, _options.CurrentValue.Database);
        return RedisKeyScan.DeleteAllAsync(server, databaseIndex, pattern, ct);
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

    // GETDEL 语义：Redis 6.2+ 才有原生 GETDEL，用等价 Lua 脚本兼容 5.x（脚本内 GET+DEL 原子执行）
    internal static readonly RedisScript TakeScript =
        new("cache:take", "local v = redis.call('GET', KEYS[1]); if v then redis.call('DEL', KEYS[1]); end; return v;", 1);

    public async Task<T?> TakeAsync<T>(string key, CancellationToken ct = default)
    {
        var result = await Database.ScriptEvaluateAsync(TakeScript.Body, [(RedisKey)key]).WaitAsync(ct);
        return result.IsNull ? default : JsonSerializer.Deserialize<T>(result.ToString(), JsonDefaults.Web);
    }

    public async Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        await Database.SetAddAsync(key, member).WaitAsync(ct);
        if (expiry.HasValue)
        {
            await Database.KeyExpireAsync(key, expiry.Value).WaitAsync(ct);
        }
    }

    public Task SetRemoveAsync(string key, string member, CancellationToken ct = default)
        => Database.SetRemoveAsync(key, member).WaitAsync(ct);

    public async Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
    {
        var members = await Database.SetMembersAsync(key).WaitAsync(ct);
        return members.Select(m => m.ToString()).ToList();
    }

    // IDistributedLock

    public Task<bool> LockTakeAsync(string key, string token, TimeSpan expiry, CancellationToken ct = default)
        => Database.LockTakeAsync(key, token, expiry).WaitAsync(ct);

    public Task<bool> LockReleaseAsync(string key, string token, CancellationToken ct = default)
        => Database.LockReleaseAsync(key, token).WaitAsync(ct);

    // IAtomicScript

    public async Task<long?> ExecuteAsync(RedisScript script, string[] keys, string[]? args = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        var redisKeys = keys.Select(static k => (RedisKey)k).ToArray();
        var redisArgs = (args ?? []).Select(static a => (RedisValue)a).ToArray();
        var result = await Database.ScriptEvaluateAsync(script.Body, redisKeys, redisArgs).WaitAsync(ct);
        if (result.IsNull)
        {
            return null;
        }

        if (!long.TryParse(result.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            // 脚本约定返回整数：非数值结果按未命中处理并留痕，避免强转异常打到调用方
            LogUnexpectedScriptResult(script.Name);
            return null;
        }

        return value;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "缓存键 {Key} 的反序列化失败，按未命中处理")]
    private partial void LogCorruptValue(string key, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "原子脚本 {Script} 返回了非数值结果，按未命中处理")]
    private partial void LogUnexpectedScriptResult(string script);
}
