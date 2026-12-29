using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 编译 LLM 结果缓存共享辅助：统一封装开关、SHA256 键计算、命中反序列化、TTL 与指标。
/// 缓存读写异常一律降级为未命中/跳过写入，绝不阻断编译主链。
/// </summary>
internal sealed partial class CompileLlmCacheHelper(
    IEnumerable<IAiKnowledgeCompileCache> caches,
    IOptions<AiRagOptions> ragOptions,
    TimeProvider timeProvider,
    ILogger logger)
{
    public const string KindWiki = "wiki";
    public const string KindClaim = "claim";
    public const string KindGraphExtract = "graph_extract";
    public const string KindGraphMerge = "graph_merge";

    private const int MinTtlDays = 1;
    private const int MaxTtlDays = 365;

    public static string BuildKey(string kind, string modelKey, string promptVersion, string canonicalInput)
    {
        var inputHash = Sha256Hex(Encoding.UTF8.GetBytes(canonicalInput));
        return Sha256Hex(Encoding.UTF8.GetBytes($"{kind}|{modelKey}|{promptVersion}|{inputHash}"));
    }

    /// <summary>读取未过期缓存并反序列化为指定结果列表/载荷；开关关闭、未命中、解析失败均返回 null。</summary>
    public async Task<T?> TryGetAsync<T>(string kind, string modelKey, string promptVersion,
        string canonicalInput, CancellationToken ct) where T : class
    {
        var cache = EnabledCache();
        if (cache is null)
        {
            return null;
        }

        var key = BuildKey(kind, modelKey, promptVersion, canonicalInput);
        try
        {
            var json = await cache.GetAsync(key, ct).ConfigureAwait(false);
            var parsed = json is null ? null : JsonSerializer.Deserialize<T>(json, JsonDefaults.Web);
            AiKnowledgeMetrics.OnCompileCache(kind, parsed is null ? "miss" : "hit");
            return parsed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.CacheReadFailed(logger, ex, kind);
            AiKnowledgeMetrics.OnCompileCache(kind, "miss");
            return null;
        }
    }

    /// <summary>仅写入已判定成功的结果；TTL 取配置并收敛在 1~365 天。</summary>
    public async Task SetAsync<T>(string kind, string modelKey, string promptVersion,
        string canonicalInput, T value, int inputTokens, int outputTokens, CancellationToken ct) where T : class
    {
        var cache = EnabledCache();
        if (cache is null)
        {
            return;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var ttlDays = Math.Clamp(ragOptions.Value.Compile.Cache.TtlDays, MinTtlDays, MaxTtlDays);
        var entry = new AiKnowledgeCompileCacheEntry(
            BuildKey(kind, modelKey, promptVersion, canonicalInput),
            kind,
            modelKey,
            promptVersion,
            JsonSerializer.Serialize(value, JsonDefaults.Web),
            nowUtc.AddDays(ttlDays),
            inputTokens,
            outputTokens);
        try
        {
            await cache.SetAsync(entry, ct).ConfigureAwait(false);
            AiKnowledgeMetrics.OnCompileCache(kind, "write");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.CacheWriteFailed(logger, ex, kind);
        }
    }

    private IAiKnowledgeCompileCache? EnabledCache()
        => ragOptions.Value.Compile.Cache.Enabled ? caches.FirstOrDefault() : null;

    private static string Sha256Hex(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "编译 LLM 缓存读取失败，按未命中继续：kind={Kind}")]
        public static partial void CacheReadFailed(ILogger logger, Exception exception, string kind);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "编译 LLM 缓存写入失败，已跳过缓存写入：kind={Kind}")]
        public static partial void CacheWriteFailed(ILogger logger, Exception exception, string kind);
    }
}
