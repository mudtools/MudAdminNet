using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 抽取结果进程内缓存装饰器（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.2.6 / F6）：
/// 附件、知识库索引、远程文件与 AI 文档读取共享同一份解析结果，扫描件 OCR 不会被反复触发。
/// <para>
/// <b>为什么自持缓存容器</b>：<c>AddMemoryCache()</c> 已由 Caching.Redis 注册，事后追加
/// <c>SizeLimit</c> 会让所有未声明 <c>Size</c> 的条目抛异常；这里用独立的有界字典把
/// “条目必须计价”的约束限制在本组件内部，不影响其他缓存消费者。
/// </para>
/// <para>
/// 键为 <c>SHA256(内容) + 扩展名 + 解析上限</c>，同一内容在不同上限下分别缓存；
/// 成功结果保留 30 分钟，失败结果只保留 1 分钟，避免同一坏文件反复 OCR。
/// </para>
/// </summary>
public sealed class CachedDocumentTextExtractor(IDocumentTextExtractor inner) : IDocumentTextExtractor
{
    /// <summary>缓存容量上限（按文本字符 ×2 粗算字节）</summary>
    private const long CapacityBytes = 128L * 1024 * 1024;

    private static readonly long SuccessTtlTicks = TimeSpan.FromMinutes(30).Ticks;
    private static readonly long FailureTtlTicks = TimeSpan.FromMinutes(1).Ticks;

    private readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.Ordinal);
    private long _size;

    /// <inheritdoc />
    public IReadOnlyCollection<string> SupportedExtensions => inner.SupportedExtensions;

    /// <inheritdoc />
    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        CancellationToken ct = default)
        => inner.ExtractAsync(content, fileName, ct);

    /// <inheritdoc />
    public async Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct = default)
    {
        var key = BuildKey(content.Span, fileName, limits);
        if (_cache.TryGetValue(key, out var cached) && !cached.IsExpired(Now))
        {
            return cached.Result;
        }

        var result = await inner.ExtractAsync(content, fileName, limits, ct).ConfigureAwait(false);
        Store(key, result);
        return result;
    }

    private static string BuildKey(ReadOnlySpan<byte> content, string fileName, DocumentExtractionLimits limits)
    {
        var hash = SHA256.HashData(content);
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        var suffix = $"{extension}|{limits.MaxChars}|{limits.MaxPdfPages}|{limits.MaxBytes}|{limits.MaxTableRows}"
                     + $"|{limits.MaxOcrPages}|{limits.OcrBudgetSeconds}|{limits.RenderDpi}";
        return Convert.ToHexString(hash) + "|" + suffix;
    }

    private void Store(string key, DocumentTextResult result)
    {
        var ttl = result.Success ? SuccessTtlTicks : FailureTtlTicks;
        var size = Math.Max(1, (long)result.Text.Length * 2);
        var entry = new Entry(result, Now + ttl, size);
        if (_cache.TryAdd(key, entry))
        {
            Interlocked.Add(ref _size, size);
        }
        else
        {
            _cache[key] = entry;
        }

        if (Interlocked.Read(ref _size) > CapacityBytes)
        {
            Trim();
        }
    }

    /// <summary>容量超限时先清过期条目，仍超限则整体清空（缓存是旁路能力，宁可丢缓存也不撑爆内存）。</summary>
    private void Trim()
    {
        var now = Now;
        foreach (var pair in _cache)
        {
            if (pair.Value.IsExpired(now) && _cache.TryRemove(pair.Key, out var removed))
            {
                Interlocked.Add(ref _size, -removed.Size);
            }
        }
        if (Interlocked.Read(ref _size) <= CapacityBytes)
        {
            return;
        }
        _cache.Clear();
        Interlocked.Exchange(ref _size, 0);
    }

    private static long Now => (long)((double)System.Diagnostics.Stopwatch.GetTimestamp()
        / System.Diagnostics.Stopwatch.Frequency * TimeSpan.TicksPerSecond);

    private sealed record Entry(DocumentTextResult Result, long ExpiresAt, long Size)
    {
        public bool IsExpired(long now) => now >= ExpiresAt;
    }
}
