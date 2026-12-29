using MudAdmin.Api.Contracts.Directory;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>后台触发器发起人目录解析：按 initiatorId 读取部门，绝不回退到当前登录用户部门。</summary>
public sealed class WorkflowTriggerInitiatorDirectory(ISystemDirectory directory)
{
    /// <summary>解析发起人直属部门；用户不存在时返回 null，由引擎按无部门语义处理。</summary>
    public Task<long?> GetDeptIdAsync(long initiatorId, CancellationToken ct = default)
        => initiatorId <= 0
            ? Task.FromResult<long?>(null)
            : directory.GetUserDeptIdAsync(initiatorId, ct);
}
