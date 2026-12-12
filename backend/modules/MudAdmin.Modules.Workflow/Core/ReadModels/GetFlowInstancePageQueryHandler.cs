using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程实例分页 Handler（对应源 FlwInstanceServiceImpl.buildQueryWrapper + pageBy*）：
/// 定义信息与业务扩展经 left join 输出；运行中/已结束按状态集合过滤；"我发起的"按 create_by 过滤。
/// </summary>
public sealed class GetFlowInstancePageQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowInstancePageQuery, PageResult<FlowInstanceVo>>
{
    public async ValueTask<PageResult<FlowInstanceVo>> Handle(GetFlowInstancePageQuery query, CancellationToken cancellationToken)
    {
        var select = await FlowInstanceProjection.BuildAsync(fsql, query.Filter, query.Scope,
            currentUser, dataScope, cancellationToken);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select
            .OrderByDescending((fi, fd) => fi.CreateTime)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync((fi, fd) => new FlowInstanceVo
            {
                Id = fi.Id,
                CreateTime = fi.CreateTime,
                UpdateTime = fi.UpdateTime,
                DelFlag = fi.DelFlag,
                DefinitionId = fi.DefinitionId,
                BusinessId = fi.BusinessId,
                NodeType = fi.NodeType,
                NodeCode = fi.NodeCode,
                NodeName = fi.NodeName,
                Variable = fi.Variable,
                FlowStatus = fi.FlowStatus,
                ActivityStatus = fi.ActivityStatus,
                Ext = fi.Ext,
                CreateBy = fi.CreateBy,
                FlowName = fd.FlowName,
                FlowCode = fd.FlowCode,
                Version = fd.Version,
                FormBindingSnapshot = fi.FormBinding,
                Category = fd.Category,
                BusinessCode = fi.BusinessCode,
                BusinessTitle = fi.BusinessTitle
            }, cancellationToken);

        await FillCurrentTaskIdsAsync(fsql, rows, cancellationToken);

        var formNames = await FlowInstanceProjection.LoadOnlineFormNameMapAsync(fsql,
            rows.Select(row => row.FormBindingSnapshot), cancellationToken);
        foreach (var row in rows)
        {
            (row.FormCustom, row.FormPath) = FormBindingView.Of(row.FormBindingSnapshot);
            var binding = WorkflowFormBinding.FromStorage(row.FormBindingSnapshot);
            if (binding.IsOnline)
            {
                row.FormName = formNames.GetValueOrDefault(binding.FormId!.Value);
            }
        }

        return PageResult.Build(rows, total);
    }

    /// <summary>
    /// 批量回填当前待办任务 id（「我发起的」页催办需要 taskId，避免逐行 N+1）：
    /// 只对运行态实例、按 instanceIds 一次 IN 查询 flow_task。
    /// 已结束实例即便残留任务行也不回填（页面按 flowStatus 判定可催办）。
    /// </summary>
    private static async Task FillCurrentTaskIdsAsync(IFreeSql fsql, List<FlowInstanceVo> rows, CancellationToken ct)
    {
        var runningIds = rows
            .Where(row => row.FlowStatus is not null && WorkflowStatus.Running.Contains(row.FlowStatus))
            .Select(row => row.Id)
            .ToArray();
        if (runningIds.Length == 0)
        {
            return;
        }

        var tasks = await fsql.Select<FlowTask>()
            .Where(t => runningIds.Contains(t.InstanceId)
                        && t.NodeType == WorkflowNodeType.Between
                        && t.FlowStatus == WorkflowTaskStatus.Pending
                        && (t.DelFlag == null || t.DelFlag != "1"))
            .OrderBy(t => t.Id)
            .ToListAsync(t => new { t.Id, t.InstanceId }, ct);
        if (tasks.Count == 0)
        {
            return;
        }

        var byInstance = tasks
            .GroupBy(task => task.InstanceId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<long>)group.Select(task => task.Id).ToList());
        foreach (var row in rows)
        {
            row.CurrentTaskIds = byInstance.GetValueOrDefault(row.Id);
        }
    }
}
