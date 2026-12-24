using System.Diagnostics;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 遥测中间件：工具调用次数/耗时/字符数指标与技能引导归因（源头为旧装饰器的 CompleteAsync），
/// 另在 WrapModel 记录模型调用耗时。标签只含闭合结果集，不携带会话/用户等高基数值。
/// </summary>
internal sealed class TelemetryMiddleware : IAiTurnMiddleware
{
    public int Order => 100;

    /// <inheritdoc />
    public async ValueTask<AiToolExecution> ToolInvokeAsync(AiTurnAttemptScope scope, AiToolInvocation invocation,
        AiToolInvokeNext next, CancellationToken ct)
    {
        var execution = await next(invocation, ct).ConfigureAwait(false);
        var tool = invocation.Function.Name;
        AiToolMetrics.CallCount.Add(1,
            new KeyValuePair<string, object?>("tool", tool),
            new KeyValuePair<string, object?>("result", execution.Outcome));
        AiToolMetrics.Duration.Record(execution.ElapsedMs,
            new KeyValuePair<string, object?>("tool", tool));
        if (execution.Chars > 0)
        {
            AiToolMetrics.ResultChars.Record(execution.Chars,
                new KeyValuePair<string, object?>("tool", tool));
        }

        // 引导归因只记「实际执行成功」的调用：超时/失败说明技能提示未能落地
        if (execution.Outcome == AiToolExecution.Success
            && scope.ToolScope.SkillGuidance is { } guidance)
        {
            await guidance.MarkSuccessAsync(invocation.Descriptor.ToolKey, ct).ConfigureAwait(false);
        }

        return execution;
    }

    /// <inheritdoc />
    public async ValueTask<T> WrapModelAsync<T>(AiTurnAttemptScope scope, AiTurnAttemptPlan plan,
        Func<AiTurnAttemptPlan, CancellationToken, ValueTask<T>> next, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var result = await next(plan, ct).ConfigureAwait(false);
            // 流式会话以「首帧是否失败」为成功口径；非流式聚合结果恒为成功返回
            var success = result switch
            {
                MudAdmin.AI.Chat.Turns.AiModelStreamSession session => session.Exception is null,
                AiModelRunResult => true,
                _ => true
            };
            AiChatMetrics.OnModelCall(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                plan.Model.ModelKey, success);
            return result;
        }
        catch
        {
            AiChatMetrics.OnModelCall(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                plan.Model.ModelKey, success: false);
            throw;
        }
    }
}
