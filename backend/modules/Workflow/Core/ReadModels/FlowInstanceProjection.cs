using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程实例读侧公共构件（源 FlwInstanceServiceImpl.buildQueryWrapper）：
/// 分页与导出共用同一 join/筛选口径，保证导出结果与列表所见一致。
/// </summary>
internal static class FlowInstanceProjection
{
    public static async Task<ISelect<FlowInstance, FlowDefinition>> BuildAsync(
        IFreeSql fsql, FlowInstanceBo filter, FlowInstanceScope scope, ICurrentUser currentUser,
        IDataScopeService dataScope, CancellationToken ct)
    {
        var select = fsql.Select<FlowInstance, FlowDefinition>()
            .LeftJoin((fi, fd) => fd.Id == fi.DefinitionId)
            .Where((fi, fd) => fi.DelFlag == null || fi.DelFlag != "1");

        var visibleInstanceIds = await WorkflowParticipantGuard.ScopeIdsAsync(fsql, currentUser, dataScope,
            "workflow:instance:list", ct);
        select = select.Where((fi, fd) => visibleInstanceIds.Contains(fi.Id));

        switch (scope)
        {
            case FlowInstanceScope.Running:
                var running = WorkflowStatus.Running;
                select = select.Where((fi, fd) => running.Contains(fi.FlowStatus));
                break;
            case FlowInstanceScope.Finished:
                var finished = WorkflowStatus.Finished;
                select = select.Where((fi, fd) => finished.Contains(fi.FlowStatus));
                break;
            case FlowInstanceScope.Current:
                select = select.Where((fi, fd) => fi.CreateBy == currentUser.UserId);
                break;
        }

        if (!string.IsNullOrWhiteSpace(filter.NodeName))
        {
            select = select.Where((fi, fd) => fi.NodeName!.Contains(filter.NodeName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowName))
        {
            select = select.Where((fi, fd) => fd.FlowName.Contains(filter.FlowName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowCode))
        {
            select = select.Where((fi, fd) => fd.FlowCode.Contains(filter.FlowCode!));
        }
        if (!string.IsNullOrWhiteSpace(filter.BusinessId))
        {
            select = select.Where((fi, fd) => fi.BusinessId == filter.BusinessId);
        }
        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim();
            select = select.Where((fi, fd) =>
                fi.BusinessId.Contains(keyword) ||
                (fi.BusinessTitle != null && fi.BusinessTitle.Contains(keyword)) ||
                (fi.BusinessCode != null && fi.BusinessCode.Contains(keyword)) ||
                fd.FlowName.Contains(keyword) ||
                fd.FlowCode.Contains(keyword));
        }
        if (filter.CreateByIds is { Length: > 0 } createByIds)
        {
            select = select.Where((fi, fd) => fi.CreateBy != null && createByIds.Contains(fi.CreateBy.Value));
        }
        if (!string.IsNullOrWhiteSpace(filter.Category) && long.TryParse(filter.Category, out var categoryId))
        {
            var categoryIds = await FlowDefinitionProjection.ExpandCategoryIdsAsync(fsql, categoryId, ct);
            select = select.Where((fi, fd) => fd.Category != null && categoryIds.Contains(fd.Category));
        }
        // 在线表单筛选：入参只有 formId，先收集节点上该表单的全部精确版本快照，再匹配实例固化快照。
        // 业务表单路由不参与在线表单筛选，也不能用缺少版本的旧 JSON 做等值匹配。
        if (!string.IsNullOrWhiteSpace(filter.FormPath) && long.TryParse(filter.FormPath.Trim(), out var formId))
        {
            var nodeBindings = await fsql.Select<FlowNode>()
                .Where(node => node.DelFlag == null || node.DelFlag != "1")
                .ToListAsync(node => node.FormBinding, ct);
            var bindings = nodeBindings
                .Select(WorkflowFormBinding.FromStorage)
                .Where(binding => binding.IsOnline && binding.FormId == formId)
                .Select(binding => binding.ToStorageJson())
                .Where(binding => binding is not null)
                .Distinct()
                .ToArray();
            select = bindings.Length == 0
                ? select.Where((fi, fd) => fi.Id == 0)
                : select.Where((fi, fd) => fi.FormBinding != null && bindings.Contains(fi.FormBinding));
        }
        else if (!string.IsNullOrWhiteSpace(filter.FormPath))
        {
            select = select.Where((fi, fd) => fi.Id == 0);
        }

        return select;
    }

    /// <summary>
    /// 批量回填在线表单名称：解析绑定快照里的 flow_form.id，一次 IN 查询 flow_form，避免逐行 N+1。
    /// </summary>
    public static async Task<IReadOnlyDictionary<long, string>> LoadOnlineFormNameMapAsync(IFreeSql fsql,
        IEnumerable<string?> bindings, CancellationToken ct)
    {
        var formIds = bindings
            .Select(WorkflowFormBinding.FromStorage)
            .Where(binding => binding.IsOnline)
            .Select(binding => binding.FormId!.Value)
            .Distinct()
            .ToArray();
        if (formIds.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var forms = await fsql.Select<FlowForm>()
            .Where(form => formIds.Contains(form.Id))
            .ToListAsync(form => new { form.Id, form.FormName }, ct);
        return forms
            .Where(form => form.FormName is not null)
            .ToDictionary(form => form.Id, form => form.FormName!);
    }
}
