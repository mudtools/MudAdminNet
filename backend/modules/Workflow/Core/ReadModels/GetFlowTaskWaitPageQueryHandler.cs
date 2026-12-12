using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 待办任务分页 Handler（对应源 FlwTaskMapper.getListRunTask）：
/// 任务 + 定义 + 实例三表左连（不 join flow_task_user，避免一人多角色导致的重复行）；
/// "我的待办"先按 flow_task_user(APPROVER/TRANSFER/DELEGATE) 解析任务 id 集合；实例处于运行态（含退回 back）才出待办。
/// </summary>
public sealed class GetFlowTaskWaitPageQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>
{
    public async ValueTask<PageResult<FlowTaskVo>> Handle(GetFlowTaskWaitPageQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        var select = fsql.Select<FlowTask, FlowDefinition, FlowInstance>()
            .LeftJoin((t, d, i) => d.Id == t.DefinitionId)
            .LeftJoin((t, d, i) => i.Id == t.InstanceId)
            .Where((t, d, i) => (t.DelFlag == null || t.DelFlag != "1")
                                     && t.NodeType == WorkflowNodeType.Between);

        var visibleInstanceIds = await WorkflowParticipantGuard.ScopeIdsAsync(fsql, currentUser, dataScope,
            "workflow:task:list", cancellationToken);
        select = select.Where((t, d, i) => visibleInstanceIds.Contains(i.Id));

        if (!query.All)
        {
            var taskIds = await LoadMyTaskIdsAsync(fsql, currentUser.UserId, cancellationToken);
            select = select.Where((t, d, i) => taskIds.Contains(t.Id));
        }

        // 运行态是公共条件（"全部待办"同样只应看到运行中的流程）：
        // 退回(back)实例上重新生成的待办必须可见，否则申请人无法重新提交；
        // 已结束实例（finish/invalid/termination）即便残留任务行也不应出现。
        var running = WorkflowStatus.Running;
        select = select.Where((t, d, i) => running.Contains(i.FlowStatus));

        select = ApplyFilters(select, filter);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select
            .OrderByDescending((t, d, i) => t.CreateTime)
            .OrderByDescending((t, d, i) => t.UpdateTime)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync((t, d, i) => new FlowTaskVo
            {
                Id = t.Id,
                CreateTime = t.CreateTime,
                UpdateTime = t.UpdateTime,
                DefinitionId = t.DefinitionId,
                InstanceId = t.InstanceId,
                FlowName = d.FlowName,
                BusinessId = i.BusinessId,
                NodeCode = t.NodeCode,
                NodeName = t.NodeName,
                NodeType = t.NodeType,
                FormBindingSnapshot = t.FormBinding,
                FlowCode = d.FlowCode,
                Version = d.Version,
                TaskVersion = t.Version,
                FlowStatus = i.FlowStatus,
                Category = d.Category,
                CreateBy = i.CreateBy,
                BusinessCode = i.BusinessCode,
                BusinessTitle = i.BusinessTitle
            }, cancellationToken);

        foreach (var row in rows)
        {
            (row.FormCustom, row.FormPath) = FormBindingView.Of(row.FormBindingSnapshot);
        }

        await FillAssigneeAsync(fsql, rows, cancellationToken);
        return PageResult.Build(rows, total);
    }

    internal static ISelect<FlowTask, FlowDefinition, FlowInstance> ApplyFilters(
        ISelect<FlowTask, FlowDefinition, FlowInstance> select, FlowTaskBo filter)
    {
        // 关键字：与「我的申请」同口径，另外补上任务节点名称（任务列表按节点办理）
        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim();
            select = select.Where((t, d, i) =>
                d.FlowName.Contains(keyword)
                || d.FlowCode.Contains(keyword)
                || t.NodeName!.Contains(keyword)
                || i.BusinessId.Contains(keyword)
                || (i.BusinessCode != null && i.BusinessCode.Contains(keyword))
                || (i.BusinessTitle != null && i.BusinessTitle.Contains(keyword)));
        }
        if (!string.IsNullOrWhiteSpace(filter.NodeName))
        {
            select = select.Where((t, d, i) => t.NodeName!.Contains(filter.NodeName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowName))
        {
            select = select.Where((t, d, i) => d.FlowName.Contains(filter.FlowName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowCode))
        {
            select = select.Where((t, d, i) => d.FlowCode.Contains(filter.FlowCode!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowStatus))
        {
            select = select.Where((t, d, i) => i.FlowStatus.Contains(filter.FlowStatus!));
        }
        if (filter.InstanceId is { } instanceId)
        {
            select = select.Where((t, d, i) => t.InstanceId == instanceId);
        }
        if (filter.CreateByIds is { Length: > 0 } createByIds)
        {
            select = select.Where((t, d, i) => i.CreateBy != null && createByIds.Contains(i.CreateBy.Value));
        }
        if (filter.BeginTime is { } beginTime)
        {
            select = select.Where((t, d, i) => t.CreateTime >= beginTime);
        }
        if (filter.EndTime is { } endTime)
        {
            select = select.Where((t, d, i) => t.CreateTime < endTime);
        }
        return select;
    }

    /// <summary>
    /// 我的待办任务 id（flow_task_user.type ∈ APPROVER/TRANSFER/DELEGATE）。
    /// 已删行由 del_flag 全局过滤器排除（FlowTaskUser 继承 LogicalDeleteEntity），此处不再重复拼条件。
    /// </summary>
    internal static async Task<long[]> LoadMyTaskIdsAsync(IFreeSql fsql, long? userId, CancellationToken ct)
    {
        if (userId is null)
        {
            return [];
        }

        var rows = await fsql.Select<FlowTaskUser>()
            .Where(a => a.UserId == userId.Value
                        && (a.Type == WorkflowUserType.Approver
                            || a.Type == WorkflowUserType.Transfer
                            || a.Type == WorkflowUserType.Delegate))
            .ToListAsync(a => a.TaskId, ct);
        return rows.Distinct().ToArray();
    }

    /// <summary>批量回填办理人 id 串（源 wrapAssigneeInfo）与候选池认领标记</summary>
    internal static async Task FillAssigneeAsync(IFreeSql fsql, List<FlowTaskVo> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var taskIds = rows.Select(row => row.Id).ToArray();
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => taskIds.Contains(a.TaskId) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);
        var byTask = users.GroupBy(user => user.TaskId)
            .ToDictionary(group => group.Key, group => string.Join(",",
                group.Select(user => user.UserId.ToString(CultureInfo.InvariantCulture))));

        // 候选池兜底节点：无办理人的待办允许用户认领，列表据此渲染「认领」按钮
        var definitionIds = rows.Select(row => row.DefinitionId).Distinct().ToArray();
        var nodeCodes = rows.Select(row => row.NodeCode).Where(code => !string.IsNullOrWhiteSpace(code))
            .Distinct().ToArray();
        var candidateNodes = (await fsql.Select<FlowNode>()
                .Where(a => definitionIds.Contains(a.DefinitionId) && nodeCodes.Contains(a.NodeCode!))
                .ToListAsync(ct))
            .Where(node => WorkflowApproverFallback.Parse(node).Mode == WorkflowFallbackMode.Candidate)
            .Select(node => (node.DefinitionId, node.NodeCode))
            .ToHashSet();

        foreach (var row in rows)
        {
            row.AssigneeIds = byTask.GetValueOrDefault(row.Id);
            row.Claimable = string.IsNullOrWhiteSpace(row.AssigneeIds)
                            && candidateNodes.Contains((row.DefinitionId, row.NodeCode!));
        }
    }
}
