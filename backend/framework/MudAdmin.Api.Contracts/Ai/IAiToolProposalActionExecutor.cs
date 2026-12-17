namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 需要提案主键的执行器（如工作流审批）：确认命令把 <c>sys_ai_tool_action.id</c> 作为幂等键传入，
/// 保证同一提案重试只产生一次业务写入。仅实现该接口的执行器会走三参重载，其余执行器不受影响。
/// </summary>
public interface IAiToolProposalActionExecutor : IAiToolActionExecutor
{
    /// <summary>确认执行：proposalId 为提案主键（幂等键），payloadJson 为预检产出的载荷。</summary>
    Task<AiToolActionResult> ExecuteAsync(long proposalId, string payloadJson,
        CancellationToken ct = default);
}
