using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

/// <summary>
/// 节点单次/多次尝试执行：每次尝试独立超时 CTS（min(节点超时, 剩余整场墙钟)）。
/// 中间失败尝试不写画布输出、不计 UsedNodes、不回调 NodeFailedAsync；
/// 仅最终成功回调一次 NodeFinishedAsync，最终失败回调一次 NodeFailedAsync。
/// </summary>
internal sealed class AiNodeAttemptExecutor(AiOrchestrationOptions options, TimeProvider clock,
    ILogger<AiNodeExecutionContext> logger)
{
    private readonly AiOrchestrationOptions _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly TimeProvider _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>单次尝试（续跑载荷只注入被挂起节点本身，恢复路径绝不重试）。</summary>
    public async Task<InFlightOutcome> ExecuteSingleAsync(BranchExecution execution, IAiNodeHandler handler,
        JsonElement? resumePayload)
    {
        var outcome = await ExecuteAttemptCoreAsync(execution, handler, resumePayload).ConfigureAwait(false);
        return await NotifyAttemptOutcomeAsync(outcome, execution.Observer, execution.Ct).ConfigureAwait(false);
    }

    /// <summary>按重试策略循环尝试，直至成功、不可重试或墙钟耗尽。</summary>
    public async Task<InFlightOutcome> ExecuteRetryAsync(BranchExecution execution, IAiNodeHandler handler,
        RetryPolicy policy)
    {
        var node = execution.Node;
        for (var attempt = 1; ; attempt++)
        {
            var branch = execution.Canvas.Clone();
            var attemptExecution = execution with { Canvas = branch };
            if (AiWorkflowRunSupport.RemainingWallClockSeconds(execution.Request, execution.Run, _clock) is <= 0)
            {
                return AiWorkflowRunSupport.WallClockOutcome(node, branch, execution.Cursor, execution.Request);
            }

            var outcome = await ExecuteAttemptCoreAsync(attemptExecution, handler, resumePayload: null)
                .ConfigureAwait(false);

            if (outcome.FailureCode is null)
            {
                if (execution.Observer is not null)
                {
                    await execution.Observer.NodeFinishedAsync(node, outcome.Data!, execution.Cursor, execution.Ct)
                        .ConfigureAwait(false);
                }

                return outcome;
            }

            if (outcome.FailureCode == AiOrchestrationRunCodes.WallClockExceeded)
            {
                return outcome;
            }

            var retryable = attempt < policy.MaxAttempts
                && policy.EffectiveRetryOn.Contains(outcome.FailureCode, StringComparer.Ordinal);
            if (!retryable)
            {
                return await NotifyFailureAsync(outcome, execution.Observer, execution.Ct).ConfigureAwait(false);
            }

            var delayMs = policy.BackoffDelayMs(attempt);
            var remainingMs = AiWorkflowRunSupport.RemainingWallClockMilliseconds(
                execution.Request, execution.Run, _clock);
            if (remainingMs <= 0)
            {
                return AiWorkflowRunSupport.WallClockOutcome(node, branch, execution.Cursor, execution.Request);
            }

            delayMs = (int)Math.Min(delayMs, Math.Floor(remainingMs));
            if (execution.Observer is not null)
            {
                await execution.Observer.NodeRetryAsync(new AiNodeRetryNotice(execution.Run.RunId, node.NodeId,
                    node.Type, attempt, outcome.FailureCode, delayMs), execution.Ct).ConfigureAwait(false);
            }

            AiOrchestrationMetrics.OnNodeRetry(node.Type, "triggered");

            try
            {
                if (delayMs > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(delayMs), _clock, execution.Ct).ConfigureAwait(false);
                }
                else
                {
                    execution.Ct.ThrowIfCancellationRequested();
                }
            }
            catch (OperationCanceledException) when (execution.Ct.IsCancellationRequested)
            {
                // 外部取消在退避期间同样原样上抛，不转为节点失败
                throw;
            }
        }
    }

    private async Task<InFlightOutcome> ExecuteAttemptCoreAsync(BranchExecution execution, IAiNodeHandler handler,
        JsonElement? resumePayload)
    {
        var node = execution.Node;
        var branch = execution.Canvas;
        var incoming = execution.Workflow.Incoming.TryGetValue(node.NodeId, out var inc) ? inc : [];
        var outgoing = execution.Workflow.Outgoing.TryGetValue(node.NodeId, out var outg) ? outg : [];
        var context = new AiNodeExecutionContext(node, branch, execution.Run, incoming, outgoing, resumePayload,
            execution.AllowStreaming, execution.Workflow, logger);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(execution.Ct);
        var timeoutSeconds = EffectiveNodeTimeoutSeconds(
            AiWorkflowRunSupport.RemainingWallClockSeconds(execution.Request, execution.Run, _clock));
        if (timeoutSeconds is > 0)
        {
            timeoutSource.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds.Value));
        }

        try
        {
            var data = await handler.ExecuteAsync(context, timeoutSource.Token).ConfigureAwait(false);
            if (data.BudgetExceeded)
            {
                const string message = "模型预算已越限";
                return new InFlightOutcome(node, branch, execution.Cursor, data,
                    AiChatErrorCodes.QuotaExceeded, message, FailFast: true, null);
            }

            return new InFlightOutcome(node, branch, execution.Cursor, data, null, null, FailFast: true, data.Suspend);
        }
        catch (OperationCanceledException) when (!execution.Ct.IsCancellationRequested)
        {
            if (AiWorkflowRunSupport.RemainingWallClockSeconds(execution.Request, execution.Run, _clock) is <= 0)
            {
                return AiWorkflowRunSupport.WallClockOutcome(node, branch, execution.Cursor, execution.Request);
            }

            var message = $"节点执行超时（{_options.NodeTimeoutSeconds} 秒）";
            var failFast = AiWorkflowRunSupport.FailFastOf(node) && execution.SuppressFailFast != true;
            return new InFlightOutcome(node, branch, execution.Cursor, null,
                AiOrchestrationRunCodes.NodeTimeout, message, failFast, null);
        }
        catch (OperationCanceledException) when (execution.Ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AiReplayRecordMissingException exception)
        {
            var failFast = (AiWorkflowRunSupport.IsAttention(AiOrchestrationRunCodes.ReplayRecordMissing)
                            || AiWorkflowRunSupport.FailFastOf(node))
                           && execution.SuppressFailFast != true;
            return new InFlightOutcome(node, branch, execution.Cursor, null,
                AiOrchestrationRunCodes.ReplayRecordMissing, exception.Message, failFast, null);
        }
        catch (AiWorkflowExecutionException exception)
        {
            var failFast = (AiWorkflowRunSupport.IsAttention(exception.Code)
                            || AiWorkflowRunSupport.FailFastOf(node))
                           && execution.SuppressFailFast != true;
            return new InFlightOutcome(node, branch, execution.Cursor, null,
                exception.Code, exception.Message, failFast, null);
        }
        catch (AiReplayRecordedFailureException exception)
        {
            // 回放命中的失败录制：按源运行错误码收敛节点失败，保证回放结论与源运行一致（不静默当成功）
            var failFast = (AiWorkflowRunSupport.IsAttention(exception.ErrorCode)
                            || AiWorkflowRunSupport.FailFastOf(node))
                           && execution.SuppressFailFast != true;
            return new InFlightOutcome(node, branch, execution.Cursor, null,
                exception.ErrorCode, exception.Message, failFast, null);
        }
        catch (Exception exception)
        {
            var failFast = AiWorkflowRunSupport.FailFastOf(node) && execution.SuppressFailFast != true;
            return new InFlightOutcome(node, branch, execution.Cursor, null,
                AiOrchestrationRunCodes.NodeFailed, exception.Message, failFast, null);
        }
    }

    private static async ValueTask<InFlightOutcome> NotifyAttemptOutcomeAsync(InFlightOutcome outcome,
        IAiRunObserver? observer, CancellationToken ct)
    {
        if (outcome.FailureCode is null)
        {
            if (observer is not null)
            {
                await observer.NodeFinishedAsync(outcome.Node, outcome.Data!, outcome.Cursor, ct)
                    .ConfigureAwait(false);
            }

            return outcome;
        }

        if (outcome.FailureCode == AiOrchestrationRunCodes.WallClockExceeded)
        {
            return outcome;
        }

        return await NotifyFailureAsync(outcome, observer, ct).ConfigureAwait(false);
    }

    private static async ValueTask<InFlightOutcome> NotifyFailureAsync(InFlightOutcome outcome,
        IAiRunObserver? observer, CancellationToken ct)
    {
        if (observer is not null)
        {
            await observer.NodeFailedAsync(outcome.Node, outcome.FailureCode!, outcome.FailureMessage ?? string.Empty,
                outcome.FailFast, ct).ConfigureAwait(false);
        }

        return outcome with { FailureNotified = true };
    }

    private double? EffectiveNodeTimeoutSeconds(double? remainingWallClockSeconds)
    {
        double? timeout = _options.NodeTimeoutSeconds > 0 ? _options.NodeTimeoutSeconds : null;
        if (remainingWallClockSeconds is > 0)
        {
            timeout = timeout is null
                ? remainingWallClockSeconds.Value
                : Math.Min(timeout.Value, remainingWallClockSeconds.Value);
        }

        return timeout;
    }
}
