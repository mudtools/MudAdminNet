using System.Globalization;

using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 实例参与人校验（发起人 / 办理人 / 抄送人）：实例只读表单与单据详情共用，
/// 防止"有数据权限但不在流程里"的人看到明细字段（数据范围之外的第二道门）。
/// </summary>
internal static class WorkflowParticipantGuard
{
    /// <summary>给实例查询叠加数据范围与参与人条件；列表、导出和详情使用同一可见性口径。</summary>
    internal static async Task<ISelect<FlowInstance>> ScopeAsync(IFreeSql fsql, ICurrentUser currentUser,
        IDataScopeService dataScope, string permissionKey, CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowInstance>()
            .Where(instance => instance.DelFlag == null || instance.DelFlag != "1");
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            instance => instance.CreateDept, instance => instance.CreateBy, permissionKey, cancellationToken);
        return ApplyParticipant(select, fsql, currentUser);
    }

    internal static async Task<IReadOnlyList<long>> ScopeIdsAsync(IFreeSql fsql, ICurrentUser currentUser,
        IDataScopeService dataScope, string permissionKey, CancellationToken cancellationToken)
    {
        var select = await ScopeAsync(fsql, currentUser, dataScope, permissionKey, cancellationToken);
        return await select.ToListAsync(instance => instance.Id, cancellationToken);
    }

    internal static ISelect<FlowInstance> ApplyParticipant(ISelect<FlowInstance> select,
        IFreeSql fsql, ICurrentUser currentUser)
    {
        if (currentUser.IsAdmin)
        {
            return select;
        }
        if (currentUser.UserId is not { } userId)
        {
            throw new DomainException("未登录，不能查看流程数据");
        }

        var userIdText = userId.ToString(CultureInfo.InvariantCulture);
        var surroundedUserId = $",{userIdText},";
        // 注意：FreeSql 用 lambda 参数名作为子查询表别名，参数名不能是数据库保留字
        // （user / read / row 等），否则 PostgreSQL 等方言会直接报语法错误。
        return select.Where(instance => instance.CreateBy == userId
            || fsql.Select<FlowTaskUser>()
                .Where(taskUser => taskUser.UserId == userId
                                   && (taskUser.DelFlag == null || taskUser.DelFlag != "1")
                                   && fsql.Select<FlowTask>()
                                       .Where(task => task.Id == taskUser.TaskId
                                                      && task.InstanceId == instance.Id
                                                      && (task.DelFlag == null || task.DelFlag != "1"))
                                       .Any())
                .Any()
            || fsql.Select<FlowTaskUser>()
                .Where(taskUser => taskUser.UserId == userId
                                   && (taskUser.DelFlag == null || taskUser.DelFlag != "1")
                                   && fsql.Select<FlowHisTask>()
                                       .Where(task => task.Id == taskUser.TaskId
                                                      && task.InstanceId == instance.Id
                                                      && (task.DelFlag == null || task.DelFlag != "1"))
                                       .Any())
                .Any()
            || fsql.Select<FlowHisTask>()
                .Where(task => task.InstanceId == instance.Id
                               && task.Approver != null
                               && ("," + task.Approver + ",").Contains(surroundedUserId)
                               && (task.DelFlag == null || task.DelFlag != "1"))
                .Any()
            || fsql.Select<FlowCc>()
                .Where(cc => cc.InstanceId == instance.Id
                             && cc.UserId == userId
                             && (cc.DelFlag == null || cc.DelFlag != "1"))
                .Any());
    }

    /// <summary>单据查询叠加数据范围，并按所属实例的参与人条件下推，避免分页/导出绕过详情守卫。</summary>
    internal static async Task<ISelect<FlowFormData>> ScopeFormDataAsync(IFreeSql fsql,
        ISelect<FlowFormData> select, ICurrentUser currentUser, IDataScopeService dataScope,
        string permissionKey, CancellationToken cancellationToken)
    {
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            data => data.CreateDept, data => data.CreateBy, permissionKey, cancellationToken);
        if (currentUser.IsAdmin)
        {
            return select;
        }
        if (currentUser.UserId is not { } userId)
        {
            throw new DomainException("未登录，不能查看流程数据");
        }

        var instances = ApplyParticipant(fsql.Select<FlowInstance>()
            .Where(instance => instance.DelFlag == null || instance.DelFlag != "1"), fsql, currentUser);
        var instanceIds = await instances.ToListAsync(instance => instance.Id, cancellationToken);
        return select.Where(data => instanceIds.Contains(data.InstanceId));
    }

    /// <summary>加载数据范围内且本人参与的实例；不可见与不存在对外使用同一提示。</summary>
    internal static async Task<FlowInstance> LoadVisibleAsync(IFreeSql fsql, ICurrentUser currentUser,
        IDataScopeService dataScope, long instanceId, string permissionKey, string notFoundMessage,
        CancellationToken cancellationToken)
    {
        var select = await ScopeAsync(fsql, currentUser, dataScope, permissionKey, cancellationToken);
        var instance = await select.Where(item => item.Id == instanceId).FirstAsync(cancellationToken)
                       ?? throw new DomainException(notFoundMessage);
        await EnsureAsync(fsql, currentUser, instance, notFoundMessage, cancellationToken);
        return instance;
    }

    /// <summary>按 taskId 加载任务并校验所属实例的数据范围与参与人，元数据接口不得绕过对象守卫。</summary>
    internal static async Task<FlowTask> LoadVisibleTaskAsync(IFreeSql fsql, ICurrentUser currentUser,
        IDataScopeService dataScope, long taskId, CancellationToken cancellationToken)
    {
        const string permissionKey = "workflow:task:list";
        const string notFoundMessage = "任务不存在！";
        var task = await fsql.Select<FlowTask>()
                       .Where(item => item.Id == taskId && (item.DelFlag == null || item.DelFlag != "1"))
                       .FirstAsync(cancellationToken)
                   ?? throw new DomainException(notFoundMessage);
        await LoadVisibleAsync(fsql, currentUser, dataScope, task.InstanceId, permissionKey, notFoundMessage,
            cancellationToken);
        return task;
    }

    public static async Task EnsureAsync(IFreeSql fsql, ICurrentUser currentUser, FlowInstance instance,
        string deniedMessage, CancellationToken cancellationToken)
    {
        if (currentUser.IsAdmin)
        {
            return;
        }
        if (currentUser.UserId is not { } userId)
        {
            throw new DomainException("未登录，不能查看流程数据");
        }
        if (instance.CreateBy == userId)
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
        if (associated.Length > 0
            && await fsql.Select<FlowTaskUser>()
                .Where(a => associated.Contains(a.TaskId)
                            && a.UserId == userId
                            && (a.DelFlag == null || a.DelFlag != "1"))
                .AnyAsync(cancellationToken))
        {
            return;
        }

        var userIdText = userId.ToString(CultureInfo.InvariantCulture);
        var handled = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instance.Id
                        && a.Approver != null
                        && ("," + a.Approver + ",").Contains($",{userIdText},")
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(cancellationToken);
        if (handled)
        {
            return;
        }

        // 抄送接收人（flow_cc）同样是参与人：能看单据详情但不能办理
        var cc = await fsql.Select<FlowCc>()
            .Where(a => a.InstanceId == instance.Id && a.UserId == userId
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(cancellationToken);
        if (cc)
        {
            return;
        }

        throw new DomainException(deniedMessage);
    }
}
