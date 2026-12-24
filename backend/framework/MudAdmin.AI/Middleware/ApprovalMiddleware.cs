using MudAdmin.Api.Contracts.Ai;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 写动作提案治理中间件：提案槽位的唯一事实仍是 <see cref="MudAdmin.AI.Tools.AiToolProposalState"/>
/// （挂在轮级作用域上），本中间件是写工具调用的治理接缝——
/// 统一记录写动作尝试（含是否已有待确认提案），供审计与指标评估，不复制槽位语义。
/// </summary>
internal sealed class ApprovalMiddleware : IAiTurnMiddleware
{
    public int Order => 300;

    /// <inheritdoc />
    public async ValueTask<AiToolExecution> ToolInvokeAsync(AiTurnAttemptScope scope, AiToolInvocation invocation,
        AiToolInvokeNext next, CancellationToken ct)
    {
        var hasPendingBefore = scope.ToolScope.Proposals.HasPending;
        var execution = await next(invocation, ct).ConfigureAwait(false);
        if (invocation.Descriptor.WritesData)
        {
            AiToolMetrics.WriteAttempt.Add(1,
                new KeyValuePair<string, object?>("tool", invocation.Function.Name),
                new KeyValuePair<string, object?>("pending_before", hasPendingBefore ? "true" : "false"),
                new KeyValuePair<string, object?>("result", execution.Outcome));
        }

        return execution;
    }
}
