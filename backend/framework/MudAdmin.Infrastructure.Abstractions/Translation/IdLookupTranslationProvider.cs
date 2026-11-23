using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Infrastructure.Abstractions.Translation;

/// <summary>
/// "ID → 文本"翻译实现基类：一次批量取数（消除逐行查询），
/// 并统一处理逗号分隔多值（源端 assigneeIds 之类的契约）。
/// 缓存语义（配置节 <c>Translation:Cache</c>）：
/// 批量读缓存（MGET，分片）→ 仅未命中项直查（分片 IN 查询）→ 正/负缓存批量回写；
/// 缓存读写异常一律降级为直查并记 Warning，不影响翻译结果与响应写出。
/// </summary>
public abstract partial class IdLookupTranslationProvider(
    ICacheStore cache,
    IOptions<TranslationCacheOptions> options,
    ILogger<IdLookupTranslationProvider> logger) : TranslationProviderBase
{
    private readonly TranslationCacheOptions _options = options.Value;

    /// <summary>缓存降级告警只提示一次（Redis 持续故障时避免每请求每分组刷屏）</summary>
    private static int _readWarned;

    private static int _writeWarned;

    /// <summary>按 ID 集合一次查询得到"ID → 文本"映射</summary>
    protected abstract Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct);

    /// <inheritdoc />
    public override async Task<string?> TranslateAsync(string source, string? other, CancellationToken ct = default)
        => (await TranslateBatchAsync([source], other, ct)).GetValueOrDefault(source);

    /// <inheritdoc />
    public override async Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(
        IReadOnlyCollection<string> sources, string? other, CancellationToken ct = default)
    {
        var parsed = new Dictionary<string, long[]>(sources.Count, StringComparer.Ordinal);
        var seen = new HashSet<long>();
        var allIds = new List<long>();
        foreach (var source in sources)
        {
            if (parsed.ContainsKey(source))
            {
                continue;
            }
            var ids = TranslationIds.Parse(source);
            parsed[source] = ids;
            foreach (var id in ids)
            {
                if (seen.Add(id))
                {
                    allIds.Add(id);
                }
            }
        }

        var values = new Dictionary<long, string?>(allIds.Count);
        if (allIds.Count > 0)
        {
            var missed = _options.Enabled ? await ReadCacheAsync(allIds, values, ct) : allIds;
            if (missed.Count > 0)
            {
                var loaded = await LoadChunkedAsync(missed, ct);
                foreach (var (id, text) in loaded)
                {
                    values[id] = text;
                }
                if (_options.Enabled)
                {
                    await WriteCacheAsync(missed, loaded, ct);
                }
            }
        }

        var result = new Dictionary<string, string?>(parsed.Count, StringComparer.Ordinal);
        foreach (var (source, ids) in parsed)
        {
            var text = TranslationIds.Join(ids, values);
            if (!string.IsNullOrEmpty(text))
            {
                result[source] = text;
            }
        }
        return result;
    }

    /// <summary>批量读缓存；返回未命中（含缓存故障降级时的全部）ID 列表</summary>
    private async Task<List<long>> ReadCacheAsync(List<long> ids, Dictionary<long, string?> values, CancellationToken ct)
    {
        var missed = new List<long>(ids.Count);
        try
        {
            var keys = new string[ids.Count];
            for (var i = 0; i < ids.Count; i++)
            {
                keys[i] = BuildKey(ids[i]);
            }

            var cached = await cache.GetManyAsync<TranslationCacheEntry>(keys, ct);
            for (var i = 0; i < ids.Count; i++)
            {
                // 命中即视为结论：正缓存给文本，负缓存（null）表示已确认不存在，不再直查
                if (cached.TryGetValue(keys[i], out var entry) && entry is not null)
                {
                    if (!string.IsNullOrEmpty(entry.Text))
                    {
                        values[ids[i]] = entry.Text;
                    }
                    continue;
                }
                missed.Add(ids[i]);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (Interlocked.Exchange(ref _readWarned, 1) == 0)
            {
                LogCacheReadFailed(ex);
            }
            return ids;
        }
        return missed;
    }

    /// <summary>按批上限分片直查，返回"ID → 文本"（含空文本，用于负缓存判定）</summary>
    private async Task<Dictionary<long, string?>> LoadChunkedAsync(List<long> ids, CancellationToken ct)
    {
        var loaded = new Dictionary<long, string?>(ids.Count);
        var chunkSize = Math.Max(1, _options.ChunkSize);
        foreach (var chunk in ids.Chunk(chunkSize))
        {
            var rows = await LoadAsync(chunk, ct);
            foreach (var (id, text) in rows)
            {
                loaded[id] = text;
            }
        }
        return loaded;
    }

    /// <summary>批量回写正/负缓存（各自 TTL）；失败只记日志</summary>
    private async Task WriteCacheAsync(List<long> ids, IReadOnlyDictionary<long, string?> loaded, CancellationToken ct)
    {
        try
        {
            var positive = new Dictionary<string, TranslationCacheEntry>(ids.Count, StringComparer.Ordinal);
            var negative = new Dictionary<string, TranslationCacheEntry>(ids.Count, StringComparer.Ordinal);
            foreach (var id in ids)
            {
                var text = loaded.TryGetValue(id, out var value) ? value : null;
                if (!string.IsNullOrEmpty(text))
                {
                    positive[BuildKey(id)] = new TranslationCacheEntry(text);
                }
                else
                {
                    negative[BuildKey(id)] = new TranslationCacheEntry(null);
                }
            }

            if (positive.Count > 0)
            {
                await cache.SetManyAsync(positive, TimeSpan.FromSeconds(Math.Max(1, _options.TtlSeconds)), ct);
            }
            if (negative.Count > 0)
            {
                await cache.SetManyAsync(negative, TimeSpan.FromSeconds(Math.Max(1, _options.NegativeTtlSeconds)), ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (Interlocked.Exchange(ref _writeWarned, 1) == 0)
            {
                LogCacheWriteFailed(ex);
            }
        }
    }

    private string BuildKey(long id) => CacheConstants.TranslationKey(TypeKey, id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "翻译缓存读取失败，降级为直查")]
    private partial void LogCacheReadFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "翻译缓存回写失败，忽略本次缓存")]
    private partial void LogCacheWriteFailed(Exception exception);
}
