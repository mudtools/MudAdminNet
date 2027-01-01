using MudAdmin.Modules.AiOrchestration.Dtos;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Application.Ports;

/// <summary>评测运行运维查询端口：只读分页检索，评测集可见性按归属人过滤。</summary>
public interface IAiEvalRunOpsQueries
{
    /// <summary>按状态 / 评测集 / 触发时间筛选，触发时刻倒序分页；归属人非空时仅返回其评测集下运行。</summary>
    Task<PageResult<AiEvalRunOpsRow>> ListAsync(AiEvalRunOpsFilter filter, long? ownerUserId,
        CancellationToken ct = default);
}
