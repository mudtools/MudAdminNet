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
/// 已办任务分页 Handler（对应源 FlwHisTaskMapper.getListFinishTask）：
/// 历史任务 + 实例 + 定义 + 业务扩展；节点类型 ∈ (1,3,4) 且排除抄送记录；"我的已办"按 approver 过滤。
/// </summary>
public sealed class GetFlowTaskFinishPageQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowTaskFinishPageQuery, PageResult<FlowHisTaskVo>>
{
    public async ValueTask<PageResult<FlowHisTaskVo>> Handle(GetFlowTaskFinishPageQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        var select = fsql.Select<FlowHisTask, FlowInstance, FlowDefinition>()
            .LeftJoin((a, i, d) => i.Id == a.InstanceId)
            .LeftJoin((a, i, d) => d.Id == a.DefinitionId)
            .Where((a, i, d) => (a.DelFlag == null || a.DelFlag != "1")
                                     && a.NodeType != null
                                     && (a.NodeType == WorkflowNodeType.Between
                                         || a.NodeType == WorkflowNodeType.Serial
                                         || a.NodeType == WorkflowNodeType.Parallel)
                                     && a.FlowStatus != WorkflowTaskStatus.Copy);

        var visibleInstanceIds = await WorkflowParticipantGuard.ScopeIdsAsync(fsql, currentUser, dataScope,
            "workflow:task:list", cancellationToken);
        select = select.Where((a, i, d) => visibleInstanceIds.Contains(i.Id));

        if (!query.All)
        {
            var userId = currentUser.UserId?.ToString(CultureInfo.CurrentCulture);
            select = select.Where((a, i, d) => a.NodeType == WorkflowNodeType.Between && a.Approver == userId);
        }

        // 关键字：与「我的申请」同口径，另外补上任务节点名称（任务列表按节点办理）
        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim();
            select = select.Where((a, i, d) =>
                d.FlowName.Contains(keyword)
                || d.FlowCode.Contains(keyword)
                || a.NodeName!.Contains(keyword)
                || i.BusinessId.Contains(keyword)
                || (i.BusinessCode != null && i.BusinessCode.Contains(keyword))
                || (i.BusinessTitle != null && i.BusinessTitle.Contains(keyword)));
        }
        if (!string.IsNullOrWhiteSpace(filter.NodeName))
        {
            select = select.Where((a, i, d) => a.NodeName!.Contains(filter.NodeName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowName))
        {
            select = select.Where((a, i, d) => d.FlowName.Contains(filter.FlowName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowCode))
        {
            select = select.Where((a, i, d) => d.FlowCode.Contains(filter.FlowCode!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowStatus))
        {
            select = select.Where((a, i, d) => i.FlowStatus.Contains(filter.FlowStatus!));
        }
        if (filter.CreateByIds is { Length: > 0 } createByIds)
        {
            select = select.Where((a, i, d) => i.CreateBy != null && createByIds.Contains(i.CreateBy.Value));
        }
        if (filter.BeginTime is { } beginTime)
        {
            select = select.Where((a, i, d) => a.CreateTime >= beginTime);
        }
        if (filter.EndTime is { } endTime)
        {
            select = select.Where((a, i, d) => a.CreateTime < endTime);
        }
        if (!string.IsNullOrWhiteSpace(filter.Category) && long.TryParse(filter.Category, out var categoryId))
        {
            var categoryIds = await FlowDefinitionProjection.ExpandCategoryIdsAsync(fsql, categoryId, cancellationToken);
            select = select.Where((a, i, d) => d.Category != null && categoryIds.Contains(d.Category));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select
            .OrderByDescending((a, i, d) => a.CreateTime)
            .OrderByDescending((a, i, d) => a.UpdateTime)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync((a, i, d) => new FlowHisTaskVo
            {
                Id = a.Id,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime,
                DefinitionId = a.DefinitionId,
                FlowName = d.FlowName,
                InstanceId = a.InstanceId,
                TaskId = a.TaskId,
                CooperateType = a.CooperateType,
                BusinessId = i.BusinessId,
                NodeCode = a.NodeCode,
                NodeName = a.NodeName,
                NodeType = a.NodeType,
                TargetNodeCode = a.TargetNodeCode,
                TargetNodeName = a.TargetNodeName,
                Approver = a.Approver,
                Collaborator = a.Collaborator,
                SkipType = a.SkipType,
                FlowStatus = i.FlowStatus,
                FlowTaskStatus = a.FlowStatus,
                Message = a.Message,
                Ext = a.Ext,
                CreateBy = i.CreateBy,
                Category = d.Category,
                FormBindingSnapshot = a.FormBinding,
                FlowCode = d.FlowCode,
                Version = d.Version,
                BusinessCode = i.BusinessCode,
                BusinessTitle = i.BusinessTitle
            }, cancellationToken);

        foreach (var row in rows)
        {
            row.RunDuration = WorkflowDuration.Format(row.CreateTime, row.UpdateTime);
            row.CooperateTypeName = CooperateTypeName(row.CooperateType);
            (row.FormCustom, row.FormPath) = FormBindingView.Of(row.FormBindingSnapshot);
        }
        return PageResult.Build(rows, total);
    }

    /// <summary>协作方式展示名（对应源 warm-flow CooperateType.getValueByKey）</summary>
    internal static string? CooperateTypeName(string? cooperateType) => cooperateType switch
    {
        "none" => "无",
        "transfer" => "转办",
        "delegate" => "委派",
        "add_signer" => "加签",
        "remove_signer" => "减签",
        _ => cooperateType
    };
}
