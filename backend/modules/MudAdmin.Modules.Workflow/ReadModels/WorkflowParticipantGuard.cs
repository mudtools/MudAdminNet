using System.Globalization;

using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 实例参与人校验（发起人 / 办理人 / 抄送人）：实例只读表单与单据详情共用，
/// 防止"有数据权限但不在流程里"的人看到明细字段（数据范围之外的第二道门）。
/// </summary>
internal static class WorkflowParticipantGuard
{
    public static async Task EnsureAsync(IFreeSql fsql, ICurrentUser currentUser, FlowInstance instance,
        string deniedMessage, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId?.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(userId))
        {
            throw new DomainException("未登录，不能查看流程表单");
        }
        if (instance.CreateBy == currentUser.UserId)
        {
            return;
        }

        var taskIds = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.Id, cancellationToken);
        var hisTaskIds = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => a.Id, cancellationToken);
        var associated = taskIds.Concat(hisTaskIds).ToArray();
        if (associated.Length == 0)
        {
            throw new DomainException(deniedMessage);
        }

        var participant = await fsql.Select<FlowUser>()
            .Where(a => associated.Contains(a.Associated)
                        && a.ProcessedBy == userId
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(cancellationToken);
        if (!participant)
        {
            throw new DomainException(deniedMessage);
        }
    }
}
