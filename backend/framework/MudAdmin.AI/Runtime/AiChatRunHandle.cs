using System.Collections.Concurrent;
using System.Text;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Runtime;

/// <summary>
/// 交互运行句柄：注册表持有的可变状态与信号闩锁。
/// <para>
/// 并发语义：停止请求按 <c>Running/Stopping</c> CAS，重复请求返回 false；graceful 信号只被护栏消费一次
/// （<see cref="TryConsumeGracefulStop"/>），避免同一步骤重复去工具/追加收口指令。
/// 时间戳与追加计数只服务查询快照与指标，不携带正文维度。
/// </para>
/// </summary>
internal sealed class AiChatRunHandle : IAiTurnRunHandle
{
    private readonly object _gate = new();
    private CancellationTokenSource? _immediateCancel;
    private string _sessionId;
    private readonly DateTime _startedAt;
    private readonly ConcurrentQueue<AiChatPendingInput> _pendingInputs = new();
    private string _status;
    private string? _stopMode;
    private bool _stopRequested;
    private bool _gracefulConsumed;
    private DateTime _lastActivityAt;
    private int _appendedCount;

    internal AiChatRunHandle(long runId, string sessionId, long ownerUserId,
        AiChatRunControlOptions control, TimeProvider timeProvider)
    {
        RunId = runId;
        _sessionId = sessionId;
        OwnerUserId = ownerUserId;
        _control = control;
        _timeProvider = timeProvider;
        _startedAt = timeProvider.GetUtcNow().UtcDateTime;
        _lastActivityAt = _startedAt;
        _status = AiChatRunStatuses.Running;
    }

    private readonly AiChatRunControlOptions _control;
    private readonly TimeProvider _timeProvider;

    /// <inheritdoc />
    public long RunId { get; }

    /// <summary>会话标识（归属校验用；首帧产出后回填）。</summary>
    internal string SessionId => _sessionId;

    /// <summary>运行开始产出会话标识后回填快照。</summary>
    internal void SetSessionId(string sessionId)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(_sessionId) && !string.IsNullOrWhiteSpace(sessionId))
            {
                _sessionId = sessionId;
            }
        }
    }

    /// <summary>登记时捕获的会话归属用户（超管旁路由控制器处理）。</summary>
    internal long OwnerUserId { get; }

    /// <summary>已接收追加条数（查询快照与上限判定）。</summary>
    internal int AppendedCount => Volatile.Read(ref _appendedCount);

    /// <summary>登记时刻（UTC）。</summary>
    internal DateTime StartedAt => _startedAt;

    /// <summary>最近一次心跳/信号/追加时刻（UTC）。</summary>
    internal DateTime LastActivityAt
    {
        get { lock (_gate) { return _lastActivityAt; } }
    }

    /// <inheritdoc />
    public string Status
    {
        get { lock (_gate) { return _status; } }
    }

    /// <inheritdoc />
    public string? StopMode
    {
        get { lock (_gate) { return _stopMode; } }
    }

    /// <inheritdoc />
    public bool IsStopRequested
    {
        get { lock (_gate) { return _stopRequested; } }
    }

    /// <inheritdoc />
    public bool IsImmediateStop
    {
        get { lock (_gate) { return _immediateCancel?.IsCancellationRequested == true; } }
    }

    /// <inheritdoc />
    public CancellationToken ImmediateStopToken
    {
        get { lock (_gate) { return (_immediateCancel ??= new CancellationTokenSource()).Token; } }
    }

    /// <inheritdoc />
    public void SetStatus(string status)
    {
        lock (_gate)
        {
            _status = status;
            _lastActivityAt = _timeProvider.GetUtcNow().UtcDateTime;
        }
    }

    /// <summary>安全边界心跳：刷新活跃时刻（不续租，内存态无回收压力外的副作用）。</summary>
    internal void Heartbeat()
    {
        lock (_gate)
        {
            _lastActivityAt = _timeProvider.GetUtcNow().UtcDateTime;
        }
    }

    /// <summary>
    /// 请求分级停止：CAS 单飞幂等。graceful 仅置信号；immediate 立即创建并触发取消源。
    /// </summary>
    /// <returns>本次请求是否首次生效；重复请求返回 false。</returns>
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
            _status = AiChatRunStatuses.Stopping;
            _lastActivityAt = _timeProvider.GetUtcNow().UtcDateTime;
            if (string.Equals(mode, AiPushStopModes.Immediate, StringComparison.Ordinal))
            {
                (_immediateCancel ??= new CancellationTokenSource()).Cancel();
            }

            return true;
        }
    }

    /// <inheritdoc />
    public Task MarkActiveAsync(CancellationToken ct)
    {
        Heartbeat();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public bool TryConsumeGracefulStop()
    {
        lock (_gate)
        {
            if (!_stopRequested || _gracefulConsumed || IsImmediateStop)
            {
                return false;
            }

            _gracefulConsumed = true;
            return true;
        }
    }

    /// <summary>入队追加输入：空白/字节/条数/时间窗上限一律拒绝；成功返回 true。</summary>
    internal bool TryEnqueueInput(string content, out string errorCode)
    {
        var trimmed = content?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            errorCode = AiChatRunErrorCodes.InvalidInput;
            return false;
        }

        if (Encoding.UTF8.GetByteCount(trimmed) > _control.MaxPendingInputBytes)
        {
            errorCode = AiChatRunErrorCodes.InvalidInput;
            return false;
        }

        lock (_gate)
        {
            if (_pendingInputs.Count >= _control.MaxAppendInputs)
            {
                errorCode = AiChatRunErrorCodes.InputRejected;
                return false;
            }

            if (Status != AiChatRunStatuses.Running)
            {
                errorCode = AiChatRunErrorCodes.NotRunning;
                return false;
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            while (_pendingInputs.TryPeek(out var oldest)
                   && now - oldest.EnqueuedAt > TimeSpan.FromSeconds(_control.AppendWindowSeconds))
            {
                _pendingInputs.TryDequeue(out _);
            }

            _pendingInputs.Enqueue(new AiChatPendingInput(trimmed, now));
            _appendedCount++;
            _lastActivityAt = now;
        }

        errorCode = AiChatRunErrorCodes.None;
        return true;
    }

    /// <summary>步前取出最早一条待追加输入（由护栏在下一模型步合并）；空队列返回 false。</summary>
    internal bool TryDequeuePendingInput(out string content)
    {
        if (_pendingInputs.TryDequeue(out var pending))
        {
            content = pending.Content;
            return true;
        }

        content = string.Empty;
        return false;
    }

    /// <summary>释放立即停止取消源（注册表移除时调用）。</summary>
    internal void Dispose()
    {
        lock (_gate)
        {
            if (_immediateCancel is not null)
            {
                _immediateCancel.Dispose();
                _immediateCancel = null;
            }
        }
    }

    internal readonly record struct AiChatPendingInput(string Content, DateTime EnqueuedAt);
}
