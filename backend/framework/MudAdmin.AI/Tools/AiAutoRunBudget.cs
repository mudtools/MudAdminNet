namespace MudAdmin.AI.Tools;

/// <summary>
/// 单次自动运行的工具调用预算（请求级作用域实例）：由运行时引擎在会话前初始化，客户端装配工具时注入护栏，
/// 引擎事后读取消耗与是否超限。
/// <para>
/// 「轮次」按<b>工具调用次数</b>保守计数——模型可能在一轮内并行发起多个调用，因此该值是真实迭代轮次的上界，
/// 宁可提前收敛也不允许无限循环；超出后护栏直接向模型返回可读错误，促使其收口并给出最终结论。
/// </para>
/// </summary>
public sealed class AiAutoRunBudget
{
    private readonly object _gate = new();
    private string? _runKey;
    private int _calls;
    private bool _exceeded;

    /// <summary>是否已被引擎初始化（未初始化时护栏完全放行，交互链路零影响）</summary>
    public bool IsActive
    {
        get { lock (_gate) { return _runKey is not null; } }
    }

    /// <summary>本次运行的幂等键（仅用于诊断与日志关联）</summary>
    public string? RunKey
    {
        get { lock (_gate) { return _runKey; } }
    }

    /// <summary>允许的最大工具调用次数（≥1）</summary>
    public int MaxCalls { get; private set; }

    /// <summary>已发生的工具调用次数（含被拒绝的那一次）</summary>
    public int Calls
    {
        get { lock (_gate) { return _calls; } }
    }

    /// <summary>是否已越过上限（越过即本轮必须收口）</summary>
    public bool Exceeded
    {
        get { lock (_gate) { return _exceeded; } }
    }

    /// <summary>初始化本次运行预算；重复调用按新运行覆盖（同一作用域只服务一次自动运行）</summary>
    public void Begin(string runKey, int maxCalls)
    {
        lock (_gate)
        {
            _runKey = runKey;
            MaxCalls = Math.Max(1, maxCalls);
            _calls = 0;
            _exceeded = false;
        }
    }

    /// <summary>登记一次工具调用；越限时返回可读原因（模型据此停止调用并收口）</summary>
    public bool TryBeginCall(out string? reason)
    {
        lock (_gate)
        {
            if (_runKey is null)
            {
                reason = null;
                return true;
            }

            _calls++;
            if (_calls > MaxCalls)
            {
                _exceeded = true;
                reason = $"已达最大工具调用次数（{MaxCalls}），请停止调用工具并直接给出最终结论";
                return false;
            }

            reason = null;
            return true;
        }
    }
}
