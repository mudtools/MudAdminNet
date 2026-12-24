using System.Diagnostics;

using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 工具调用护栏中间件（源头为旧内联装饰器的超时/错误信封/预算分支）：
/// 自动运行次数闸门 → 单轮工具预算 → 链接令牌超时 → 执行 → 统一登记预算。
/// 用户主动取消原样上抛且不登记预算；其余异常转结构化错误信封，业务错误码透传。
/// </summary>
internal sealed class ToolGuardMiddleware : IAiTurnMiddleware
{
    public int Order => 200;

    /// <inheritdoc />
    public ValueTask<AiToolExecution> ToolInvokeAsync(AiTurnAttemptScope scope, AiToolInvocation invocation,
        AiToolInvokeNext next, CancellationToken ct)
        => InvokeAsync(scope, invocation, next, ct);

    private static async ValueTask<AiToolExecution> InvokeAsync(AiTurnAttemptScope scope,
        AiToolInvocation invocation, AiToolInvokeNext next, CancellationToken ct)
    {
        // 自动运行轮次上限优先于单轮工具预算：越限即要求模型收口，避免「预算层层嵌套」导致失控
        var autoRun = scope.AutoRun;
        if (autoRun is not null && !autoRun.TryBeginCall(out var autoRunError))
        {
            return BudgetExhausted(scope, "agent_run_limit_exceeded", autoRunError!);
        }

        var budget = scope.ToolBudget;
        if (!budget.TryBeginCall(out var budgetError))
        {
            return BudgetExhausted(scope, "tool_budget_exhausted", budgetError!);
        }

        var startedAt = Stopwatch.GetTimestamp();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(scope.ToolTimeout);
        try
        {
            var execution = await next(invocation, timeoutCts.Token).ConfigureAwait(false);
            var elapsedMs = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
            budget.CompleteCall(execution.Chars);
            return execution with { Outcome = AiToolExecution.Success, ErrorCode = null, ElapsedMs = elapsedMs };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            var elapsedMs = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
            var payload = AiToolErrorEnvelope.Error("tool_timeout",
                $"工具执行超时（{scope.ToolTimeout.TotalSeconds:0} 秒）");
            var chars = AiToolErrorEnvelope.CharsOf(payload);
            budget.CompleteCall(chars);
            return new AiToolExecution(payload, AiToolExecution.Timeout, "tool_timeout", elapsedMs, chars);
        }
        catch (Exception ex)
        {
            // 只透出可读原因，不把堆栈交给模型；子智能体链路的业务错误码必须原样透传
            var (code, message) = ex is AiChatException chatException
                ? (chatException.ErrorCode, chatException.Message)
                : ("tool_failed", $"工具执行失败：{ex.Message}");
            var elapsedMs = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
            var payload = AiToolErrorEnvelope.Error(code, message);
            var chars = AiToolErrorEnvelope.CharsOf(payload);
            budget.CompleteCall(chars);
            return new AiToolExecution(payload, AiToolExecution.Failed, code, elapsedMs, chars);
        }
    }

    private static AiToolExecution BudgetExhausted(AiTurnAttemptScope scope, string code, string message)
    {
        var payload = AiToolErrorEnvelope.Error(code, message);
        var chars = AiToolErrorEnvelope.CharsOf(payload);
        scope.ToolBudget.CompleteCall(chars);
        return new AiToolExecution(payload, AiToolExecution.BudgetExhausted, code, 0, chars);
    }
}
