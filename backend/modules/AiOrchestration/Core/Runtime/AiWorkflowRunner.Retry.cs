using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 节点单次/多次尝试执行半边：每次尝试独立超时 CTS（min(节点超时, 剩余整场墙钟)）。
/// 中间失败尝试不写画布输出、不计 UsedNodes、不回调 NodeFailedAsync。
/// 仅最终成功回调一次 NodeFinishedAsync，最终失败回调一次 NodeFailedAsync。
/// </summary>
public sealed partial class AiWorkflowRunner
{
    private async Task<InFlightOutcome> ExecuteSingleAttemptAsync(
        AiCompiledNode node,
        IAiNodeHandler handler,
        AiCanvasState branch,
        int cursor,
        AiWorkflowRunRequest request,
        AiWorkflowRunContext run,
        AiCompiledWorkflow workflow,
        JsonElement? resumePayload,
        bool allowStreaming,
        bool? suppressFailFast,
        IAiRunObserver? observer,
        CancellationToken ct)
    {
        var outcome = await ExecuteAttemptCoreAsync(node, handler, branch, cursor, request, run, workflow,
            resumePayload, allowStreaming, suppressFailFast, ct).ConfigureAwait(false);
        return await NotifyAttemptOutcomeAsync(outcome, observer, ct).ConfigureAwait(false);
    }

    private async Task<InFlightOutcome> ExecuteRetryLoopAsync(
        AiCompiledNode node,
        IAiNodeHandler handler,
        AiCanvasState main,
        int cursor,
        AiWorkflowRunRequest request,
        AiWorkflowRunContext run,
        AiCompiledWorkflow workflow,
        bool allowStreaming,
        bool? suppressFailFast,
        RetryPolicy policy,
        IAiRunObserver? observer,
        CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var branch = main.Clone();
            if (RemainingWallClockSeconds(request, run) is <= 0)
            {
                return WallClockOutcome(node, branch, cursor, request);
            }

            var outcome = await ExecuteAttemptCoreAsync(node, handler, branch, cursor, request, run, workflow,
                resumePayload: null, allowStreaming, suppressFailFast, ct).ConfigureAwait(false);

            if (outcome.FailureCode is null)
            {
                if (observer is not null)
                {
                    await observer.NodeFinishedAsync(node, outcome.Data!, cursor, ct).ConfigureAwait(false);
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
                return await NotifyFailureAsync(outcome, observer, ct).ConfigureAwait(false);
            }

            var delayMs = policy.BackoffDelayMs(attempt);
            var remainingMs = RemainingWallClockMilliseconds(request, run);
            if (remainingMs <= 0)
            {
                return WallClockOutcome(node, branch, cursor, request);
            }

            delayMs = (int)Math.Min(delayMs, Math.Floor(remainingMs));
            if (observer is not null)
            {
                await observer.NodeRetryAsync(new AiNodeRetryNotice(run.RunId, node.NodeId, node.Type,
                    attempt, outcome.FailureCode, delayMs), ct).ConfigureAwait(false);
            }

            AiOrchestrationMetrics.OnNodeRetry(node.Type, "triggered");

            try
            {
                if (delayMs > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(delayMs), _clock, ct).ConfigureAwait(false);
                }
                else
                {
                    ct.ThrowIfCancellationRequested();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // 外部取消在退避期间同样原样上抛，不转为节点失败
                throw;
            }
        }
    }

    private async Task<InFlightOutcome> ExecuteAttemptCoreAsync(
        AiCompiledNode node,
        IAiNodeHandler handler,
        AiCanvasState branch,
        int cursor,
        AiWorkflowRunRequest request,
        AiWorkflowRunContext run,
        AiCompiledWorkflow workflow,
        JsonElement? resumePayload,
        bool allowStreaming,
        bool? suppressFailFast,
        CancellationToken ct)
    {
        var incoming = workflow.Incoming.TryGetValue(node.NodeId, out var inc) ? inc : [];
        var outgoing = workflow.Outgoing.TryGetValue(node.NodeId, out var outg) ? outg : [];
        var context = new AiNodeExecutionContext(node, branch, run, incoming, outgoing, resumePayload,
            allowStreaming, workflow, _logger);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timeoutSeconds = EffectiveNodeTimeoutSeconds(RemainingWallClockSeconds(request, run));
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
                return new InFlightOutcome(node, branch, cursor, data,
                    AiChatErrorCodes.QuotaExceeded, message, FailFast: true, null);
            }

            return new InFlightOutcome(node, branch, cursor, data, null, null, FailFast: true, data.Suspend);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (RemainingWallClockSeconds(request, run) is <= 0)
            {
                return WallClockOutcome(node, branch, cursor, request);
            }

            var message = $"节点执行超时（{_options.NodeTimeoutSeconds} 秒）";
            var failFast = FailFastOf(node) && suppressFailFast != true;
            return new InFlightOutcome(node, branch, cursor, null,
                AiOrchestrationRunCodes.NodeTimeout, message, failFast, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AiReplayRecordMissingException exception)
        {
            var failFast = (IsAttention(AiOrchestrationRunCodes.ReplayRecordMissing) || FailFastOf(node))
                && suppressFailFast != true;
            return new InFlightOutcome(node, branch, cursor, null,
                AiOrchestrationRunCodes.ReplayRecordMissing, exception.Message, failFast, null);
        }
        catch (AiWorkflowExecutionException exception)
        {
            var failFast = (IsAttention(exception.Code) || FailFastOf(node)) && suppressFailFast != true;
            return new InFlightOutcome(node, branch, cursor, null,
                exception.Code, exception.Message, failFast, null);
        }
        catch (AiReplayRecordedFailureException exception)
        {
            // 回放命中的失败录制：按源运行错误码收敛节点失败，保证回放结论与源运行一致（不静默当成功）
            var failFast = (IsAttention(exception.ErrorCode) || FailFastOf(node)) && suppressFailFast != true;
            return new InFlightOutcome(node, branch, cursor, null,
                exception.ErrorCode, exception.Message, failFast, null);
        }
        catch (Exception exception)
        {
            var failFast = FailFastOf(node) && suppressFailFast != true;
            return new InFlightOutcome(node, branch, cursor, null,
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

    private static InFlightOutcome WallClockOutcome(AiCompiledNode node, AiCanvasState branch, int cursor,
        AiWorkflowRunRequest request)
        => new(node, branch, cursor, null, AiOrchestrationRunCodes.WallClockExceeded,
            $"运行墙钟预算已耗尽（{request.BudgetWallClockSeconds} 秒），节点 {node.NodeId} 终止",
            FailFast: true, Suspend: null);

    private double? EffectiveNodeTimeoutSeconds(double? remainingWallClockSeconds)
    {
        double? timeout = _options.NodeTimeoutSeconds > 0 ? _options.NodeTimeoutSeconds : null;
        if (remainingWallClockSeconds is > 0)
        {
            timeout = timeout is null ? remainingWallClockSeconds.Value : Math.Min(timeout.Value, remainingWallClockSeconds.Value);
        }

        return timeout;
    }

    private double? RemainingWallClockSeconds(AiWorkflowRunRequest request, AiWorkflowRunContext run)
    {
        if (request.BudgetWallClockSeconds <= 0)
        {
            return null;
        }

        var elapsed = (_clock.GetUtcNow() - run.StartedAt).TotalSeconds;
        return request.BudgetWallClockSeconds - elapsed;
    }

    private double RemainingWallClockMilliseconds(AiWorkflowRunRequest request, AiWorkflowRunContext run)
        => (RemainingWallClockSeconds(request, run) ?? double.MaxValue) * 1000d;
}
