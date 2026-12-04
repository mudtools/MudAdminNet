using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Caching;

/// <summary>
/// 分布式 Embedding 缓存实现（F-28）：键 <c>ai:emb:{modelKey}:{SHA256(text)}</c>，TTL 由
/// <c>Ai:Rag:EmbeddingCacheTtlSeconds</c> 控制。
/// <para>
/// <b>失败语义</b>：<see cref="ICacheStore"/> 抛异常一律吞掉并退化为"不缓存"，
/// 索引与检索主链路不受影响（Redis 不可用时检索仍成功）。
/// </para>
/// <para>
/// 值序列化：<c>float[]</c>（<see cref="ICacheStore"/> 由实现统一负责序列化策略）。
/// 缓存内容是向量而非原文，键为 SHA256 不可逆推。
/// </para>
/// </summary>
public sealed partial class DistributedEmbeddingCache(
    ICacheStore cacheStore,
    IOptions<AiRagOptions> ragOptions,
    ILogger<DistributedEmbeddingCache> logger) : IEmbeddingCache
{
    private const string KeyPrefix = "ai:emb";

    public async Task<IReadOnlyDictionary<string, ReadOnlyMemory<float>>> GetManyAsync(string modelKey,
        IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var result = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        if (!ragOptions.Value.EmbeddingCacheEnabled || texts.Count == 0 || string.IsNullOrWhiteSpace(modelKey))
        {
            return result;
        }

        // 同一批内可能有重复文本：先去重，避免对同一键重复读取。
        var keyByText = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var text in texts)
        {
            if (text.Length > 0)
            {
                keyByText.TryAdd(text, BuildKey(modelKey, text));
            }
        }

        if (keyByText.Count == 0)
        {
            return result;
        }

        try
        {
            var cached = await cacheStore.GetManyAsync<float[]>(keyByText.Values.ToArray(), ct);
            foreach (var (text, key) in keyByText)
            {
                if (cached.TryGetValue(key, out var vector) && vector is { Length: > 0 })
                {
                    result[text] = vector;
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
            Log.LogCacheReadFailed(logger, ex, keyByText.Count);
            return new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        }

        return result;
    }

    public async Task SetManyAsync(string modelKey, IReadOnlyDictionary<string, ReadOnlyMemory<float>> vectors,
        CancellationToken ct = default)
    {
        if (!ragOptions.Value.EmbeddingCacheEnabled || vectors.Count == 0 || string.IsNullOrWhiteSpace(modelKey))
        {
            return;
        }

        var ttl = TimeSpan.FromSeconds(Math.Max(1, ragOptions.Value.EmbeddingCacheTtlSeconds));
        var payload = new Dictionary<string, float[]>(vectors.Count, StringComparer.Ordinal);
        foreach (var (text, vector) in vectors)
        {
            if (text.Length > 0 && vector.Length > 0)
            {
                payload[BuildKey(modelKey, text)] = vector.ToArray();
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

    /// <summary>缓存键：<c>ai:emb:{modelKey}:{SHA256(text)}</c>（文本不落键，不可逆推）。</summary>
    internal static string BuildKey(string modelKey, string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return $"{KeyPrefix}:{modelKey}:{Convert.ToHexString(hash)}";
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存读取失败（{Count} 条），已退化为不缓存")]
        public static partial void LogCacheReadFailed(ILogger logger, Exception exception, int count);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Embedding 缓存写入失败（{Count} 条），已退化为不缓存")]
        public static partial void LogCacheWriteFailed(ILogger logger, Exception exception, int count);
    }
}
