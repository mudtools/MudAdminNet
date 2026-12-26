using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 抽取结果进程内缓存装饰器（docs/需求说明-05-AI.md）：附件、知识库索引、远程文件与 AI 文档读取共享同一份解析结果，避免扫描件 OCR 反复触发。
/// 自持有界字典而非 AddMemoryCache：后者已注册，事后追加 SizeLimit 会让未声明 Size 的条目抛异常；
/// 键 = SHA256(内容) + 扩展名 + 解析上限，成功 30 分钟、失败 1 分钟；不带 limits 的重载按 DocumentExtractionLimitsFactory 归一后同样走缓存。
/// </summary>
public sealed class CachedDocumentTextExtractor : IDocumentTextExtractor
{
    /// <summary>缓存容量上限（按文本字符 ×2 粗算字节）</summary>
    private const long CapacityBytes = 128L * 1024 * 1024;

    private static readonly long SuccessTtlTicks = TimeSpan.FromMinutes(30).Ticks;
    private static readonly long FailureTtlTicks = TimeSpan.FromMinutes(1).Ticks;

    private readonly IDocumentTextExtractor _inner;
    private readonly DocumentExtractionLimits _defaultLimits;
    private readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.Ordinal);

    // 同键在途任务：并发请求同一文档时只真正解析一次，其余等待方共享结果，避免扫描件 OCR 被并发触发多遍
    private readonly ConcurrentDictionary<string, Lazy<Task<DocumentTextResult>>> _inFlight = new(StringComparer.Ordinal);
    private long _size;

    public CachedDocumentTextExtractor(IDocumentTextExtractor inner, IOptions<AiOptions> options)
    {
        _inner = inner;
        _defaultLimits = DocumentExtractionLimitsFactory.ForAttachment(options.Value.Attachment, options.Value.Rag);
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> SupportedExtensions => _inner.SupportedExtensions;

    /// <summary>当前缓存占用估算（字节），供容量治理与单测断言。</summary>
    internal long EstimatedSizeBytes => Interlocked.Read(ref _size);

    /// <inheritdoc />
    public Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        CancellationToken ct = default)
        => ExtractAsync(content, fileName, _defaultLimits, ct);

    /// <inheritdoc />
    public async Task<DocumentTextResult> ExtractAsync(ReadOnlyMemory<byte> content, string fileName,
        DocumentExtractionLimits limits, CancellationToken ct = default)
    {
        var key = BuildKey(content.Span, fileName, limits);
        if (_cache.TryGetValue(key, out var cached) && !cached.IsExpired(Now))
        {
            return cached.Result;
        }

        // 单飞：同键并发只派发一次内层解析。注意此处共享首位调用方的 CancellationToken——
        // 若首个请求被取消，后续等待方会一并收到取消；失败（含取消）会在 finally 中移除占位，允许重试
        var pending = _inFlight.GetOrAdd(key,
            _ => new Lazy<Task<DocumentTextResult>>(
                () => _inner.ExtractAsync(content, fileName, limits, ct),
                LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            var result = await pending.Value.ConfigureAwait(false);
            Store(key, result);
            return result;
        }
        finally
        {
            _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<DocumentTextResult>>>(key, pending));
        }
    }

    private static string BuildKey(ReadOnlySpan<byte> content, string fileName, DocumentExtractionLimits limits)
    {
        var hash = SHA256.HashData(content);
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        // 抽取语义（流水线版本/模型/开关）必须进键：升级模型或切换版面/方向/印章后不能复用旧结果
        var suffix = $"{extension}|{DocumentExtractionPipeline.Version}"
                     + $"|{limits.MaxChars}|{limits.MaxPdfPages}|{limits.MaxBytes}|{limits.MaxTableRows}"
                     + $"|{limits.MaxOcrPages}|{limits.OcrBudgetSeconds}|{limits.RenderDpi}"
                     + $"|{limits.OcrModelSize}|{limits.LayoutAnalysisEnabled}|{limits.OrientationCorrectionEnabled}"
                     + $"|{limits.UnwarpEnabled}|{limits.SealRecognitionEnabled}"
                     // 执行档位摘要（后端参数变更后必须换键，docs/需求说明-06-AI知识库.md）
                     + $"|{limits.Ocr.DigestKey}|{limits.Layout.DigestKey}"
                     // 区域语义描述：描述文本会进入分段正文，改开关/模型/预算必须换键，
                     // 否则「关掉再打开」会静默复用旧结果（与索引 digest 的 Extraction 维度同源）。
                     + $"|{limits.RegionDescriptionEnabled}|{limits.RegionDescribeModel}"
                     + $"|{limits.RegionDescribeMaxCount}|{limits.RegionDescribeBudgetSeconds}"
                     // 多模态裁剪图独立于视觉描述产出：只开 MediaRefs 时也要换键，否则复用无媒体载荷的旧结果
                     + $"|{limits.MediaRefsEnabled}";
        return Convert.ToHexString(hash) + "|" + suffix;
    }

    /// <summary>写入缓存并维护容量统计；同键替换按差值调整，不做整表重算。</summary>
    internal void Store(string key, DocumentTextResult result)
    {
        var ttl = result.Success ? SuccessTtlTicks : FailureTtlTicks;
        var size = Math.Max(1, (long)result.Text.Length * 2);
        var entry = new Entry(result, Now + ttl, size);
        while (true)
        {
            if (_cache.TryGetValue(key, out var existing))
            {
                if (_cache.TryUpdate(key, entry, existing))
                {
                    // 替换同键条目时按差值调整容量，避免长跑进程的占用统计单调漂移。
                    Interlocked.Add(ref _size, entry.Size - existing.Size);
                    break;
                }
                continue;
            }
            if (_cache.TryAdd(key, entry))
            {
                Interlocked.Add(ref _size, entry.Size);
                break;
            }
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
