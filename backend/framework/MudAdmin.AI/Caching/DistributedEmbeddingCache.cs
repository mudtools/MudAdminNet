using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Caching;

/// <summary>
/// 分布式 Embedding 缓存：直接使用调用方生成的带命名空间缓存键（<c>emb2:</c>/<c>emb2fn:</c> 前缀），
/// TTL 由 <c>Ai:Rag:EmbeddingCacheTtlSeconds</c> 控制；值为向量 + 有效 token 数 + 裁剪标记，键不可逆推原文。
/// <b>失败语义</b>：<see cref="ICacheStore"/> 异常一律吞掉并退化为不缓存，绝不击穿索引/检索主链路
/// （Redis 不可用时检索仍成功）；序列化策略由 <see cref="ICacheStore"/> 实现负责。
/// </summary>
public sealed partial class DistributedEmbeddingCache(
    ICacheStore cacheStore,
    IOptions<AiRagOptions> ragOptions,
    ILogger<DistributedEmbeddingCache> logger) : IEmbeddingCache
{
    public async Task<IReadOnlyDictionary<string, CachedEmbedding>> GetManyAsync(string modelKey,
        IReadOnlyList<string> cacheKeys, CancellationToken ct = default)
    {
        var result = new Dictionary<string, CachedEmbedding>(StringComparer.Ordinal);
        if (!ragOptions.Value.EmbeddingCacheEnabled || cacheKeys.Count == 0 || string.IsNullOrWhiteSpace(modelKey))
        {
            return result;
        }

        // 同一批内可能有重复键：先去重，避免对同一键重复读取。
        var keys = new HashSet<string>(cacheKeys, StringComparer.Ordinal);
        keys.RemoveWhere(static key => key.Length == 0);
        if (keys.Count == 0)
        {
            return result;
        }

        try
        {
            var cached = await cacheStore.GetManyAsync<CachedEmbedding>(keys.ToArray(), ct);
            foreach (var key in keys)
            {
                if (cached.TryGetValue(key, out var item) && item.Vector is { Length: > 0 })
                {
                    result[key] = item;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 缓存不可用：退化为不缓存，绝不击穿检索/索引主链路。
            Log.LogCacheReadFailed(logger, ex, keys.Count);
            return new Dictionary<string, CachedEmbedding>(StringComparer.Ordinal);
        }

        return result;
    }

    public async Task SetManyAsync(string modelKey, IReadOnlyDictionary<string, CachedEmbedding> vectors,
        CancellationToken ct = default)
    {
        if (!ragOptions.Value.EmbeddingCacheEnabled || vectors.Count == 0 || string.IsNullOrWhiteSpace(modelKey))
        {
            return;
        }

        var ttl = TimeSpan.FromSeconds(Math.Max(1, ragOptions.Value.EmbeddingCacheTtlSeconds));
        var payload = new Dictionary<string, CachedEmbedding>(vectors.Count, StringComparer.Ordinal);
        foreach (var (key, item) in vectors)
        {
            if (key.Length > 0 && item.Vector is { Length: > 0 })
            {
                payload[key] = item;
            }
        }

        if (payload.Count == 0)
        {
            return;
        }

        try
        {
            await cacheStore.SetManyAsync(payload, ttl, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogCacheWriteFailed(logger, ex, payload.Count);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存读取失败（{Count} 条），已退化为不缓存")]
        public static partial void LogCacheReadFailed(ILogger logger, Exception exception, int count);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存写入失败（{Count} 条），已退化为不缓存")]
        public static partial void LogCacheWriteFailed(ILogger logger, Exception exception, int count);
    }
}
