using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.AI.Runtime;

/// <summary>
/// 单次 Push 运行的内存信号句柄：数据库行是权威，本对象只做低延迟传递与并发合并。
/// <para>
/// 信号由 <c>IAiPushTurnController</c>（HTTP 请求线程）写入，执行引擎在安全边界读取；
/// immediate 模式额外持有取消源，供引擎把在途尝试尽快中断。库侧 CAS 负责单飞幂等，
/// 因此内存态允许丢失（进程崩溃后由租约回收归位）。
/// </para>
/// </summary>
internal sealed class AiPushTurnHandle : IDisposable
{
    private readonly AiPushTurnRuntime _runtime;
    private readonly object _gate = new();
    private readonly long _runId;
    private string _status;
    private string? _preemptPayloadJson;
    private DateTime? _preemptExpireAtUtc;
    private string? _stopMode;
    private bool _stopRequested;
    private CancellationTokenSource? _immediateCancel;

    internal AiPushTurnHandle(AiPushTurnRuntime runtime, long runId, string status)
    {
        _runtime = runtime;
        _runId = runId;
        _status = status;
    }

    /// <summary>关联运行标识（与库行 run_id 一致）。</summary>
    internal long RunId => _runId;

    /// <summary>内存镜像状态（展示/诊断用；权威在库）。</summary>
    internal string Status
    {
        get { lock (_gate) { return _status; } }
    }

    /// <summary>停止信号是否已生效。</summary>
    internal bool IsStopRequested
    {
        get { lock (_gate) { return _stopRequested; } }
    }

    /// <summary>停止模式（graceful / immediate）。</summary>
    internal string? StopMode
    {
        get { lock (_gate) { return _stopMode; } }
    }

    /// <summary>立即停止是否已生效。</summary>
    internal bool IsImmediateStop
    {
        get { lock (_gate) { return _immediateCancel?.IsCancellationRequested == true; } }
    }

    /// <summary>
    /// 立即停止取消令牌：句柄生命周期内恒定，首次访问即创建。
    /// 执行引擎在每次模型/工具步骤前把它与请求令牌链接，使 immediate 信号能即时中断在途调用；
    /// 库侧 stopping 行在重启归位时经 <see cref="RequestStop"/> 恢复同一信号。
    /// </summary>
    internal CancellationToken ImmediateStopToken
    {
        get { lock (_gate) { return (_immediateCancel ??= new CancellationTokenSource()).Token; } }
    }

    /// <summary>进入执行边界：planning → active 并续租。</summary>
    internal Task MarkActiveAsync(CancellationToken ct) => _runtime.MarkActiveAsync(_runId, ct);

    /// <summary>安全边界心跳续租。</summary>
    internal Task HeartbeatAsync(CancellationToken ct) => _runtime.HeartbeatAsync(_runId, ct);

    /// <summary>消费纠偏信号（安全边界注入点）。</summary>
    internal Task<(bool Applied, string? Message, bool TimedOut)> ConsumePreemptAsync(CancellationToken ct)
        => _runtime.ConsumePreemptAsync(_runId, ct);

    /// <summary>本轮收尾归 idle。</summary>
    internal Task CompleteAsync(CancellationToken ct) => _runtime.CompleteAsync(_runId, ct);

    /// <summary>释放立即停止取消源（收尾时调用）。</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _immediateCancel?.Dispose();
            _immediateCancel = null;
        }
    }

    internal void SetStatus(string status)
    {
        lock (_gate) { _status = status; }
    }

    /// <summary>暂存纠偏载荷（库侧已 CAS 成功）；已有未消费信号时不覆盖。</summary>
    internal bool TryStagePreempt(string payloadJson, DateTime expireAtUtc)
    {
        lock (_gate)
        {
            if (!string.IsNullOrEmpty(_preemptPayloadJson))
            {
                return false;
            }

            _preemptPayloadJson = payloadJson;
            _preemptExpireAtUtc = expireAtUtc;
            return true;
        }
    }

    /// <summary>消费纠偏：过期信号按未应用处理并清空，返回是否在有效期内被应用。</summary>
    internal bool ConsumePreempt(DateTime nowUtc, out string payloadJson)
    {
        lock (_gate)
        {
            payloadJson = _preemptPayloadJson ?? string.Empty;
            var expireAt = _preemptExpireAtUtc;
            _preemptPayloadJson = null;
            _preemptExpireAtUtc = null;
            return payloadJson.Length > 0 && (expireAt is null || expireAt > nowUtc);
        }
    }

    /// <summary>清空纠偏（消费落库后调用，保持库与内存一致）。</summary>
    internal void ClearPreempt()
    {
        lock (_gate)
        {
            _preemptPayloadJson = null;
            _preemptExpireAtUtc = null;
        }
    }

    /// <summary>请求停止：重复请求返回 false（CAS 语义在内存侧的投影）。</summary>
    internal bool RequestStop(string mode)
    {
        lock (_gate)
        {
            if (_stopRequested)
            {
                return false;
            }

            _stopRequested = true;
            _stopMode = mode;
            if (string.Equals(mode, AiPushStopModes.Immediate, StringComparison.Ordinal))
            {
                _immediateCancel ??= new CancellationTokenSource();
                _immediateCancel.Cancel();
            }

            return true;
        }
    }
}
