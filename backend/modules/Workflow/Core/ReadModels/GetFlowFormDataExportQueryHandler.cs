using FreeSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 单据导出 Handler：筛选条件与数据权限与分页同口径；表头 = 业务列 + 表单字段列 + 固定尾列。
/// 先计数后取数：超过 <c>WorkflowFormDataOptions.ExportMaxRows</c> 直接拒绝，避免把大结果集拉回内存。
/// </summary>
public sealed class GetFlowFormDataExportQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IFlowFormRepository forms,
    ISystemDirectory directory,
    IDictService dictionaries,
    IOptions<WorkflowFormDataOptions> formDataOptions)
    : IQueryHandler<GetFlowFormDataExportQuery, FlowFormDataExportVo>
{
    private const string StatusDictType = "wf_business_status";

    public async ValueTask<FlowFormDataExportVo> Handle(GetFlowFormDataExportQuery query,
        CancellationToken cancellationToken)
    {
        var select = FlowFormDataFilters.Apply(fsql,
            fsql.Select<FlowFormData>().Where(a => a.FormId == query.FormId), query.Query);
        select = await WorkflowParticipantGuard.ScopeFormDataAsync(fsql, select, currentUser, dataScope,
            "workflow:form:data:list", cancellationToken);

        var maxRows = Math.Max(1, formDataOptions.Value.ExportMaxRows);
        var total = await select.CountAsync(cancellationToken);
        if (total > maxRows)
        {
            throw new ServiceException($"本次导出 {total} 行，超过单次上限 {maxRows} 行，请缩小筛选范围后重试");
        }

        var rows = await select
            .OrderByDescending(a => a.CreateTime)
            .OrderByDescending(a => a.Id)
            .ToListAsync(cancellationToken);

        // 动态表头按结果集实际使用的各版本取字段并集（历史单据跨版本时列不丢失），同路径只保留首次出现
        var versionMap = await forms.GetVersionMapAsync(
            rows.Select(row => row.FormVersionId).Distinct().ToList(), cancellationToken);
        var fieldMap = new Dictionary<string, WorkflowFieldDescriptor>(StringComparer.Ordinal);
        foreach (var version in versionMap.Values.OrderBy(version => version.Version))
        {
            foreach (var field in WorkflowFormRuleValidator.ExtractFields(version.FormContent))
            {
                var path = field.Path ?? field.Field;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    fieldMap.TryAdd(path, field);
                }
            }
        }
        var fields = fieldMap.Values
            .Where(field => !string.IsNullOrWhiteSpace(field.Path ?? field.Field))
            .ToList();

        var headers = new List<string>(fields.Count + 6) { "业务单号", "业务标题" };
        headers.AddRange(fields.Select(field => field.Title ?? field.Field ?? field.Path ?? "字段"));
        headers.AddRange(["申请人", "流程状态", "当前节点", "提交时间"]);

        var instanceIds = rows.Select(row => row.InstanceId).Distinct().ToList();
        Dictionary<long, (string? FlowStatus, string? NodeName)> instanceMap = [];
        if (instanceIds.Count > 0)
        {
            var instances = await fsql.Select<FlowInstance>()
                .Where(a => instanceIds.Contains(a.Id))
                .ToListAsync(a => new { a.Id, a.FlowStatus, a.NodeName }, cancellationToken);
            instanceMap = instances.ToDictionary(item => item.Id,
                item => ((string?)item.FlowStatus, item.NodeName));
        }

        var creatorIds = rows.Where(row => row.CreateBy is not null)
            .Select(row => row.CreateBy!.Value).Distinct().ToArray();
        var names = creatorIds.Length == 0
            ? new Dictionary<long, string>()
            : new Dictionary<long, string>(await directory.GetUserNamesAsync(creatorIds, cancellationToken));
        var statusLabels = await dictionaries.GetAllDictAsync(StatusDictType, cancellationToken);

        var values = new List<IReadOnlyList<object?>>(rows.Count);
        foreach (var row in rows)
        {
            instanceMap.TryGetValue(row.InstanceId, out var instance);
            var data = WorkflowFormDataCells.Parse(row.Data);
            var cells = new List<object?>(headers.Count)
            {
                row.BusinessId,
                row.BusinessTitle
            };
            foreach (var field in fields)
            {
                cells.Add(WorkflowFormDataCells.Read(data, field.Path ?? field.Field!));
            }

            cells.Add(row.CreateBy is { } creator ? names.GetValueOrDefault(creator) : null);
            cells.Add(instance.FlowStatus is { } status
                ? statusLabels.GetValueOrDefault(status, status)
                : null);
            cells.Add(instance.NodeName);
            cells.Add(row.CreateTime);
            values.Add(cells);
        }

        return new FlowFormDataExportVo { Headers = headers, Rows = values };
    }
}
