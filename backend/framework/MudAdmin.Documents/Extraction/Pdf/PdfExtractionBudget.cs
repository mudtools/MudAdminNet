namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>预算水位（阶段前快速判断用）。</summary>
internal enum PdfBudgetLevel
{
    Available,
    Exhausted,
}

/// <summary>
/// 识别预算（页数 + 时长）：并发 worker 通过同一实例争用，全部读写加锁；页数按<b>去重页</b>计，
/// 时长窗覆盖归一化、版面、表结构、印章与 OCR 全部推理，耗尽后剩余页直接进入不可读并在注记中说明，<b>不抛超时异常</b>。
/// </summary>
internal sealed class PdfExtractionBudget
{
    /// <summary>页内展平预留（秒）：全尺寸 UVDoc 推理成本高，剩余预算不足时跳过展平但不影响方向校正。</summary>
    public static readonly TimeSpan UnwarpReserve = TimeSpan.FromSeconds(5);

    /// <summary>版面阶段预留（秒）：低于该值时不再启动版面/表格推理，保住正文 OCR 预算。</summary>
    public static readonly TimeSpan LayoutReserve = TimeSpan.FromSeconds(3);

    /// <summary>印章阶段预留（秒）：低于该值时印章区域按正文保留（内容不丢）。</summary>
    public static readonly TimeSpan SealReserve = TimeSpan.FromSeconds(2);

    /// <summary>单张表格结构预留（秒）：逐表判断，不足则该表降级为区域文本。</summary>
    public static readonly TimeSpan TableReserve = TimeSpan.FromSeconds(1.5);

    private readonly object _gate = new();
    private readonly int _maxPages;
    private readonly TimeSpan _deadline;
    private readonly TimeProvider _clock;
    private readonly long _start;
    private readonly HashSet<int> _consumedPages = [];

    public PdfExtractionBudget(int maxPages, double budgetSeconds, TimeProvider clock)
    {
        _maxPages = Math.Max(0, maxPages);
        _deadline = TimeSpan.FromSeconds(Math.Max(0, budgetSeconds));
        _clock = clock;
        _start = clock.GetTimestamp();
    }

    /// <summary>预算是否已耗尽（页数用尽或超时）。</summary>
    public bool IsExhausted
    {
        get
        {
            lock (_gate)
            {
                return _consumedPages.Count >= _maxPages || IsTimeExhausted;
            }
        }
    }

    /// <summary>当前<b>时间</b>水位（阶段前快速判断用）：与页数无关——页入口已由 <see cref="IsExhausted"/> 统一拦截，阶段内只看剩余时长。</summary>
    public PdfBudgetLevel Level
    {
        get
        {
            lock (_gate)
            {
                return IsTimeExhausted ? PdfBudgetLevel.Exhausted : PdfBudgetLevel.Available;
            }
        }
    }

    /// <summary>剩余时长（不为负）。</summary>
    public TimeSpan Remaining
    {
        get
        {
            lock (_gate)
            {
                var left = _deadline - _clock.GetElapsedTime(_start);
                return left < TimeSpan.Zero ? TimeSpan.Zero : left;
            }
        }
    }

    /// <summary>该页是否已计入页数预算。</summary>
    public bool HasConsumed(int page)
    {
        lock (_gate)
        {
            return _consumedPages.Contains(page);
        }
    }

    /// <summary>为指定页占用预算；已耗尽或该页已计过时返回 false 且不占用。</summary>
    public bool TryConsume(int page)
    {
        lock (_gate)
        {
            if (IsExhausted || !_consumedPages.Add(page))
            {
                return false;
            }
            return true;
        }
    }

    private bool IsTimeExhausted => _clock.GetElapsedTime(_start) >= _deadline;
}
