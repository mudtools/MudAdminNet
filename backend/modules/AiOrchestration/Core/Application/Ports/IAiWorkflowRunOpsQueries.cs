using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Application.Ports;

/// <summary>编排运行运维查询端口：只读分页检索，不改写运行状态。</summary>
public interface IAiWorkflowRunOpsQueries
{
    /// <summary>按来源 / 状态 / 智能体 / 任务 / 触发时间筛选，触发时刻倒序分页。</summary>
    Task<PageResult<SysAiWorkflowRun>> ListAsync(AiWorkflowRunOpsFilter filter,
        CancellationToken ct = default);
}
