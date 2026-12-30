using MudAdmin.Modules.AiOrchestration.Compile;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 观察者管线：按注册顺序串行回调，持久化型观察者（检查点/事件）在前、展示型（SSE）在后。
/// <para>
/// 持久化型抛错即上抛收敛；展示型自行吞异常。管线本身不区分类型，
/// 顺序契约由编排层构造保证——禁止把展示型放在持久化型之前，避免「帧已发出但检查点未落」。
/// </para>
/// </summary>
internal sealed class AiRunObserverPipeline(IEnumerable<IAiRunObserver> observers) : IAiRunObserver
{
    private readonly IReadOnlyList<IAiRunObserver> _observers = observers?.ToList()
        ?? throw new ArgumentNullException(nameof(observers));

    /// <inheritdoc />
    public bool AcceptsStreaming => _observers.Any(static observer => observer.AcceptsStreaming);

    /// <inheritdoc />
    public async ValueTask NodeStartedAsync(AiCompiledNode node, CancellationToken ct = default)
    {
        foreach (var observer in _observers)
        {
            await observer.NodeStartedAsync(node, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask NodeFinishedAsync(AiCompiledNode node, AiNodeExecutionData data, int cursor,
        CancellationToken ct = default)
    {
        foreach (var observer in _observers)
        {
            await observer.NodeFinishedAsync(node, data, cursor, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask NodeFailedAsync(AiCompiledNode node, string code, string message, bool failFast,
        CancellationToken ct = default)
    {
        foreach (var observer in _observers)
        {
            await observer.NodeFailedAsync(node, code, message, failFast, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask NodeRetryAsync(AiNodeRetryNotice notice, CancellationToken ct = default)
    {
        foreach (var observer in _observers)
        {
            await observer.NodeRetryAsync(notice, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask BranchMatchedAsync(AiCompiledNode node, string? nextNodeId, string? condition,
        CancellationToken ct = default)
    {
        foreach (var observer in _observers)
        {
            await observer.BranchMatchedAsync(node, nextNodeId, condition, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask VariablesAssignedAsync(AiCompiledNode node,
        IReadOnlyList<AiVariableAssignment> assignments, CancellationToken ct = default)
    {
        foreach (var observer in _observers)
        {
            await observer.VariablesAssignedAsync(node, assignments, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<long> CheckpointWrittenAsync(AiRunCheckpoint checkpoint, CancellationToken ct = default)
    {
        var written = 0L;
        foreach (var observer in _observers)
        {
            var id = await observer.CheckpointWrittenAsync(checkpoint, ct).ConfigureAwait(false);
            if (id > 0)
            {
                written = id;
            }
        }

        return written;
    }

    /// <inheritdoc />
    public async ValueTask SuspendedAsync(AiNodeSuspend suspend, AiRunCheckpoint checkpoint,
        CancellationToken ct = default)
    {
        foreach (var observer in _observers)
        {
            await observer.SuspendedAsync(suspend, checkpoint, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask FaultedAsync(string code, string message, CancellationToken ct = default)
    {
        foreach (var observer in _observers)
        {
            await observer.FaultedAsync(code, message, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask RunCancelledAsync(string errorCode, CancellationToken ct = default)
    {
        foreach (var observer in _observers)
        {
            await observer.RunCancelledAsync(errorCode, ct).ConfigureAwait(false);
        }
    }
}
