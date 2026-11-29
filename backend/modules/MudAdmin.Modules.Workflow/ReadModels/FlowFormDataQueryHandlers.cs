using FreeSql;

using Microsoft.Extensions.Configuration;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

// 单据读侧（flow_form_data 投影）：状态/当前节点由 flow_instance 派生，不落冗余状态列（C-06）。

/// <summary>单据筛选条件（分页与导出共用；状态经实例 EXISTS 子查询，避免拉回全量实例）</summary>
internal static class FlowFormDataFilters
{
    internal static ISelect<FlowFormData> Apply(IFreeSql fsql, ISelect<FlowFormData> select,
        FlowFormDataQueryBo filter)
    {
        select = select
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Keyword),
                a => a.BusinessId.Contains(filter.Keyword!)
                     || (a.BusinessTitle != null && a.BusinessTitle.Contains(filter.Keyword!)))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.BusinessId), a => a.BusinessId.Contains(filter.BusinessId!))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.BusinessTitle),
                a => a.BusinessTitle != null && a.BusinessTitle.Contains(filter.BusinessTitle!))
            .WhereIf(filter.BeginTime is not null, a => a.CreateTime >= filter.BeginTime)
            .WhereIf(filter.EndTime is not null, a => a.CreateTime <= filter.EndTime);

        if (filter.CreateByIds is { Length: > 0 } creatorIds)
        {
            select = select.Where(a => a.CreateBy != null && creatorIds.Contains(a.CreateBy.Value));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var status = filter.Status.Trim();
            select = select.Where(a => fsql.Select<FlowInstance>()
                .Where(instance => instance.Id == a.InstanceId
                                   && instance.FlowStatus == status
                                   && (instance.DelFlag == null || instance.DelFlag != "1"))
                .Any());
        }

        return select;
    }
}

/// <summary>
/// 单据分页 Handler：表单维度 + 筛选条件 + 数据权限叠加；
/// 状态筛选经实例 EXISTS 子查询完成，展示状态与节点名按页内实例批量回填。
/// </summary>
public sealed class GetFlowFormDataPageQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IFlowFormRepository forms,
    ISystemDirectory directory)
    : IQueryHandler<GetFlowFormDataPageQuery, PageResult<FlowFormDataVo>>
{
    public async ValueTask<PageResult<FlowFormDataVo>> Handle(GetFlowFormDataPageQuery query,
        CancellationToken cancellationToken)
    {
        var select = FlowFormDataFilters.Apply(fsql,
            fsql.Select<FlowFormData>().Where(a => a.FormId == query.FormId), query.Query);

        select = await WorkflowParticipantGuard.ScopeFormDataAsync(fsql, select, currentUser, dataScope,
            "workflow:form:data:list", cancellationToken);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        var orders = OrderByMapper.Map<FlowFormData>(pageRequest);
        if (orders.Count == 0)
        {
            select = select.OrderByDescending(a => a.CreateTime).OrderByDescending(a => a.Id);
        }
        else
        {
            foreach (var order in orders)
            {
                select = select.OrderByPropertyName(order.Column, order.Ascending);
            }
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return PageResult.Build(new List<FlowFormDataVo>(), total);
        }

        var instanceIds = rows.Select(row => row.InstanceId).Distinct().ToList();
        var instances = await fsql.Select<FlowInstance>()
            .Where(a => instanceIds.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.FlowStatus, a.NodeName }, cancellationToken);
        var instanceMap = instances.ToDictionary(item => item.Id);

        var creatorIds = rows.Where(row => row.CreateBy is not null)
            .Select(row => row.CreateBy!.Value).Distinct().ToArray();
        var names = creatorIds.Length == 0
            ? new Dictionary<long, string>()
            : new Dictionary<long, string>(await directory.GetUserNamesAsync(creatorIds, cancellationToken));

        // 表单编码取表头；版本号按各行固化的 form_version_id 批量回填（历史单据按发起时版本展示）
        var form = await forms.GetAsync(query.FormId, cancellationToken);
        var versionMap = await forms.GetVersionMapAsync(
            rows.Select(row => row.FormVersionId).Distinct().ToList(), cancellationToken);

        var list = rows.Select(row =>
        {
            instanceMap.TryGetValue(row.InstanceId, out var instance);
            return new FlowFormDataVo
            {
                Id = row.Id,
                FormId = row.FormId,
                FormCode = form?.FormCode,
                FormVersion = versionMap.TryGetValue(row.FormVersionId, out var version)
                    ? FlowFormVersion.Format(version.Version)
                    : null,
                DefinitionId = row.DefinitionId,
                InstanceId = row.InstanceId,
                BusinessId = row.BusinessId,
                BusinessTitle = row.BusinessTitle,
                Data = WorkflowVariables.DeserializeFormData(row.Data),
                Status = instance?.FlowStatus,
                NodeName = instance?.NodeName,
                CreateBy = row.CreateBy,
                CreateByName = row.CreateBy is { } creator ? names.GetValueOrDefault(creator) : null,
                CreateTime = row.CreateTime
            };
        }).ToList();
        return PageResult.Build(list, total);
    }
}

/// <summary>
/// 单据详情 Handler：先过数据范围（不可见等价不存在，防 IDOR），再过实例参与人（发起/办理/抄送）。
/// 只读渲染所需表单内容随详情返回，避免前端二次拼装。
/// </summary>
public sealed class GetFlowFormDataDetailQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IFlowFormRepository forms,
    ISystemDirectory directory)
    : IQueryHandler<GetFlowFormDataDetailQuery, FlowFormDataDetailVo>
{
    public async ValueTask<FlowFormDataDetailVo> Handle(GetFlowFormDataDetailQuery query,
        CancellationToken cancellationToken)
    {
        var select = await WorkflowParticipantGuard.ScopeFormDataAsync(fsql, fsql.Select<FlowFormData>(),
            currentUser, dataScope, "workflow:form:data:list", cancellationToken);
        var data = await select.Where(a => a.Id == query.Id).FirstAsync(cancellationToken)
                       ?? throw new DomainException("单据不存在");

        var instance = await fsql.Select<FlowInstance>()
                           .Where(a => a.Id == data.InstanceId && (a.DelFlag == null || a.DelFlag != "1"))
                           .FirstAsync(cancellationToken)
                       ?? throw new DomainException("单据不存在");
        await WorkflowParticipantGuard.EnsureAsync(fsql, currentUser, instance, "无权查看该单据", cancellationToken);

        var form = await forms.GetAsync(data.FormId, cancellationToken);
        var version = await forms.GetVersionAsync(data.FormVersionId, cancellationToken);
        var names = data.CreateBy is { } creator
            ? await directory.GetUserNamesAsync([creator], cancellationToken)
            : new Dictionary<long, string>();

        return new FlowFormDataDetailVo
        {
            Id = data.Id,
            FormId = data.FormId,
            FormCode = form?.FormCode,
            FormVersion = version is null ? null : FlowFormVersion.Format(version.Version),
            DefinitionId = data.DefinitionId,
            InstanceId = data.InstanceId,
            BusinessId = data.BusinessId,
            BusinessTitle = data.BusinessTitle,
            Status = instance.FlowStatus,
            NodeName = instance.NodeName,
            CreateBy = data.CreateBy,
            CreateByName = data.CreateBy is { } id ? names.GetValueOrDefault(id) : null,
            CreateTime = data.CreateTime,
            Data = WorkflowVariables.DeserializeFormData(data.Data),
            Form = form is null ? null : DesignerDefaults.MapForm(form, version)
        };
    }
}

/// <summary>
/// 单据统计 Handler：总数 + 七个流程状态的可见单据数；
/// 每个状态以实例 EXISTS 子查询计数，避免把投影全量拉回内存。
/// </summary>
public sealed class GetFlowFormDataStatisticsQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetFlowFormDataStatisticsQuery, FlowFormDataStatisticsVo>
{
    private static readonly string[] AllStatuses =
    [
        WorkflowStatus.Draft,
        WorkflowStatus.Waiting,
        WorkflowStatus.Back,
        WorkflowStatus.Cancel,
        WorkflowStatus.Finish,
        WorkflowStatus.Invalid,
        WorkflowStatus.Termination
    ];

    public async ValueTask<FlowFormDataStatisticsVo> Handle(GetFlowFormDataStatisticsQuery query,
        CancellationToken cancellationToken)
    {
        // ISelect 的 Where 会累加条件：每个状态用独立查询，避免前一个状态条件残留
        async Task<ISelect<FlowFormData>> ScopedSelectAsync()
        {
            var scoped = fsql.Select<FlowFormData>();
            if (query.FormId is { } formId)
            {
                scoped = scoped.Where(a => a.FormId == formId);
            }
            return await WorkflowParticipantGuard.ScopeFormDataAsync(fsql, scoped, currentUser, dataScope,
                "workflow:form:data:list", cancellationToken);
        }

        var result = new FlowFormDataStatisticsVo
        {
            Total = await (await ScopedSelectAsync()).CountAsync(cancellationToken)
        };
        foreach (var status in AllStatuses)
        {
            var select = await ScopedSelectAsync();
            result.Statuses.Add(new FlowFormDataStatusCountVo
            {
                Status = status,
                Count = await select.Where(a => fsql.Select<FlowInstance>()
                    .Where(instance => instance.Id == a.InstanceId
                                       && instance.FlowStatus == status
                                       && (instance.DelFlag == null || instance.DelFlag != "1"))
                    .Any()).CountAsync(cancellationToken)
            });
        }
        return result;
    }
}

/// <summary>
/// 单据导出 Handler：筛选条件与数据权限与分页同口径；表头 = 业务列 + 表单字段列 + 固定尾列。
/// 先计数后取数：超过 <c>Workflow:FormData:ExportMaxRows</c> 直接拒绝，避免把大结果集拉回内存。
/// </summary>
public sealed class GetFlowFormDataExportQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IFlowFormRepository forms,
    ISystemDirectory directory,
    IDictService dictionaries,
    IConfiguration configuration)
    : IQueryHandler<GetFlowFormDataExportQuery, FlowFormDataExportVo>
{
    private const string StatusDictType = "wf_business_status";
    private const int DefaultExportMaxRows = 10_000;

    public async ValueTask<FlowFormDataExportVo> Handle(GetFlowFormDataExportQuery query,
        CancellationToken cancellationToken)
    {
        var select = FlowFormDataFilters.Apply(fsql,
            fsql.Select<FlowFormData>().Where(a => a.FormId == query.FormId), query.Query);
        select = await WorkflowParticipantGuard.ScopeFormDataAsync(fsql, select, currentUser, dataScope,
            "workflow:form:data:list", cancellationToken);

        var maxRows = configuration.GetValue("Workflow:FormData:ExportMaxRows", DefaultExportMaxRows);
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
