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
        // 在线表单筛选：按实例默认绑定快照精确匹配（与列表「表单」列同口径）；
        // 选项值只会是表单 id，业务表单路由不参与筛选（比较存储原文，必然不命中）
        if (!string.IsNullOrWhiteSpace(filter.FormPath))
        {
            var formPath = filter.FormPath.Trim();
            var formBinding = long.TryParse(formPath, out var formId)
                ? new WorkflowFormBinding(WorkflowFormBindingKind.Online, formId, null).ToStorageJson()
                : formPath;
            select = select.Where((fi, fd) => fi.FormBinding == formBinding);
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

/// <summary>
/// 流程实例导出 Handler（源 export：与分页同筛选口径，不分页）：
/// 复用 <see cref="FlowInstanceProjection"/> 构建查询，导出列见 <see cref="FlowInstanceExportVo"/>；
/// 表单名按定义级绑定回填，申请人昵称经系统目录批量取数（导出不经 JSON 翻译管线）。
/// </summary>
public sealed class GetFlowInstanceExportQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope, ISystemDirectory directory)
    : IQueryHandler<GetFlowInstanceExportQuery, IReadOnlyList<FlowInstanceExportVo>>
{
    public async ValueTask<IReadOnlyList<FlowInstanceExportVo>> Handle(GetFlowInstanceExportQuery query,
        CancellationToken cancellationToken)
    {
        var select = await FlowInstanceProjection.BuildAsync(fsql, query.Filter, query.Scope,
            currentUser, dataScope, cancellationToken);
        var rows = await select
            .OrderByDescending((fi, fd) => fi.CreateTime)
            .ToListAsync((fi, fd) => new
            {
                fi.CreateTime,
                fi.NodeName,
                fi.FlowStatus,
                fi.CreateBy,
                fd.FlowName,
                fd.FlowCode,
                fd.Version,
                fi.FormBinding,
                fi.BusinessTitle
            }, cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var formNames = await FlowInstanceProjection.LoadOnlineFormNameMapAsync(fsql,
            rows.Select(row => row.FormBinding), cancellationToken);
        var userIds = rows
            .Where(row => row.CreateBy.HasValue)
            .Select(row => row.CreateBy!.Value)
            .Distinct()
            .ToArray();
        var userNames = userIds.Length == 0
            ? new Dictionary<long, string>()
            : await directory.GetUserNamesAsync(userIds, cancellationToken);

        return rows.Select(row =>
        {
            var binding = WorkflowFormBinding.FromStorage(row.FormBinding);
            return new FlowInstanceExportVo
            {
                FlowName = row.FlowName,
                NodeName = row.NodeName,
                FlowCode = row.FlowCode,
                FormName = binding.IsOnline ? formNames.GetValueOrDefault(binding.FormId!.Value) : null,
                CreateByName = row.CreateBy is { } createBy ? userNames.GetValueOrDefault(createBy) : null,
                Version = row.Version,
                FlowStatus = row.FlowStatus,
                BusinessTitle = row.BusinessTitle,
                CreateTime = row.CreateTime
            };
        }).ToList();
    }
}

/// <summary>
/// 实例列表「表单」筛选选项 Handler：扫描实例默认绑定快照中的在线表单，
/// 去重后按表单名称排序；选项值与分页 FormPath 筛选同口径。
/// </summary>
public sealed class GetFlowInstanceFormOptionsQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowInstanceFormOptionsQuery, IReadOnlyList<FlowFormOptionVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormOptionVo>> Handle(GetFlowInstanceFormOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var select = await WorkflowParticipantGuard.ScopeAsync(fsql, currentUser, dataScope,
            "workflow:instance:list", cancellationToken);
        var formIds = (await select
                .Where(fi => fi.FormBinding != null)
                .Distinct()
                .ToListAsync(fi => fi.FormBinding, cancellationToken))
            .Select(WorkflowFormBinding.FromStorage)
            .Where(binding => binding.IsOnline)
            .Select(binding => binding.FormId!.Value)
            .Distinct()
            .ToArray();
        if (formIds.Length == 0)
        {
            return [];
        }

        return (await fsql.Select<FlowForm>()
                .Where(form => formIds.Contains(form.Id))
                .ToListAsync(form => new { form.Id, form.FormName }, cancellationToken))
            .Where(form => !string.IsNullOrEmpty(form.FormName))
            .OrderBy(form => form.FormName, StringComparer.Ordinal)
            .Select(form => new FlowFormOptionVo
            {
                FormPath = form.Id.ToString(CultureInfo.InvariantCulture),
                FormName = form.FormName
            })
            .ToList();
    }
}

/// <summary>按业务 id 查实例详情 Handler（源 queryByBusinessId：实例 + 定义字段合并）</summary>
public sealed class GetFlowInstanceByBusinessIdQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowInstanceByBusinessIdQuery, FlowInstanceVo?>
{
    public async ValueTask<FlowInstanceVo?> Handle(GetFlowInstanceByBusinessIdQuery query, CancellationToken cancellationToken)
    {
        var select = await WorkflowParticipantGuard.ScopeAsync(fsql, currentUser, dataScope,
            "workflow:instance:list", cancellationToken);
        var instance = await select.Where(fi => fi.BusinessId == query.BusinessId).FirstAsync(cancellationToken);
        if (instance is null)
        {
            return null;
        }
        await WorkflowParticipantGuard.EnsureAsync(fsql, currentUser, instance, WorkflowMessages.InstanceNotFound,
            cancellationToken);

        var vo = await fsql.Select<FlowInstance, FlowDefinition>()
            .LeftJoin((fi, fd) => fd.Id == fi.DefinitionId)
            .Where((fi, fd) => fi.Id == instance.Id)
            .FirstAsync((fi, fd) => new FlowInstanceVo
            {
                Id = fi.Id,
                CreateTime = fi.CreateTime,
                UpdateTime = fi.UpdateTime,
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
        return vo is null ? null : WithBinding(vo);

        static FlowInstanceVo WithBinding(FlowInstanceVo value)
        {
            (value.FormCustom, value.FormPath) = FormBindingView.Of(value.FormBindingSnapshot);
            return value;
        }
    }
}

/// <summary>
/// 流程轨迹 Handler（源 flowHisTaskList(instanceId, businessId)）：
/// 先运行中待办任务（附办理人），再历史任务（按办结时间倒序）；返回 { list, instanceId }。
/// </summary>
public sealed class GetFlowHisTaskTimelineQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowHisTaskTimelineQuery, FlowHisTaskTimelineVo>
{
    public async ValueTask<FlowHisTaskTimelineVo> Handle(GetFlowHisTaskTimelineQuery query, CancellationToken cancellationToken)
    {
        if (query.InstanceId is null && string.IsNullOrWhiteSpace(query.BusinessId))
        {
            throw new DomainException("流程实例 ID 和业务 ID 不能同时为空");
        }

        var select = await WorkflowParticipantGuard.ScopeAsync(fsql, currentUser, dataScope,
            "workflow:instance:list", cancellationToken);
        var instance = query.InstanceId is { } instanceId
            ? await select.Where(a => a.Id == instanceId).FirstAsync(cancellationToken)
            : await select.Where(a => a.BusinessId == query.BusinessId!).FirstAsync(cancellationToken);

        if (instance is null
            || (!string.IsNullOrWhiteSpace(query.BusinessId) && instance.BusinessId != query.BusinessId))
        {
            throw new DomainException(WorkflowMessages.InstanceNotFound);
        }
        await WorkflowParticipantGuard.EnsureAsync(fsql, currentUser, instance, WorkflowMessages.InstanceNotFound,
            cancellationToken);

        var timeline = new List<FlowHisTaskVo>();

        // 运行中任务：状态列保留任务自身 flow_status（pending/back），不覆盖成实例状态
        var runningTasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        if (runningTasks.Count > 0)
        {
            var taskIds = runningTasks.Select(a => a.Id).ToArray();
            var users = await fsql.Select<FlowTaskUser>()
                .Where(a => taskIds.Contains(a.TaskId) && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(cancellationToken);
            var usersByTask = users.Where(a => a.TaskId > 0)
                .GroupBy(a => a.TaskId)
                .ToDictionary(group => group.Key, group => string.Join(",",
                    group.Select(user => user.UserId.ToString(CultureInfo.InvariantCulture))));

            foreach (var task in runningTasks)
            {
                var (formCustom, formPath) = FormBindingView.Of(task.FormBinding);
                timeline.Add(new FlowHisTaskVo
                {
                    Id = task.Id,
                    CreateTime = task.CreateTime,
                    DefinitionId = task.DefinitionId,
                    InstanceId = task.InstanceId,
                    NodeCode = task.NodeCode,
                    NodeName = task.NodeName,
                    NodeType = task.NodeType,
                    FlowTaskStatus = task.FlowStatus,
                    FormCustom = formCustom,
                    FormPath = formPath,
                    Approver = usersByTask.GetValueOrDefault(task.Id)
                });
            }
        }

        // 历史任务：只取中间节点，按办结时间倒序
        var hisTasks = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instance.Id
                        && a.NodeType == WorkflowNodeType.Between
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.UpdateTime)
            .ToListAsync(cancellationToken);
        var fieldChanges = await BuildFieldChangesAsync(instance.Id, hisTasks, cancellationToken);
        foreach (var his in hisTasks)
        {
            var (formCustom, formPath) = FormBindingView.Of(his.FormBinding);
            timeline.Add(new FlowHisTaskVo
            {
                Id = his.Id,
                CreateTime = his.CreateTime,
                UpdateTime = his.UpdateTime,
                DefinitionId = his.DefinitionId,
                InstanceId = his.InstanceId,
                TaskId = his.TaskId,
                NodeCode = his.NodeCode,
                NodeName = his.NodeName,
                NodeType = his.NodeType,
                TargetNodeCode = his.TargetNodeCode,
                TargetNodeName = his.TargetNodeName,
                Approver = his.Approver,
                CooperateType = his.CooperateType,
                Collaborator = his.Collaborator,
                SkipType = his.SkipType,
                FlowTaskStatus = his.FlowStatus,
                Message = his.Message,
                Ext = his.Ext,
                FormCustom = formCustom,
                FormPath = formPath,
                RunDuration = WorkflowDuration.Format(his.CreateTime, his.UpdateTime),
                FieldChanges = fieldChanges.GetValueOrDefault(his.Id) ?? []
            });
        }

        return new FlowHisTaskTimelineVo { List = timeline, InstanceId = instance.Id };
    }

    /// <summary>
    /// 字段变更：按办理时间升序遍历变量快照，逐步 diff 其中的 formData。
    /// 首条带快照的留痕作为基线不出变更；无快照的留痕（自动通过等）跳过且不打断基线。
    /// </summary>
    private async Task<Dictionary<long, IReadOnlyList<FlowHisTaskFieldChangeVo>>> BuildFieldChangesAsync(
        long instanceId, IReadOnlyList<FlowHisTask> hisTasks, CancellationToken ct)
    {
        var result = new Dictionary<long, IReadOnlyList<FlowHisTaskFieldChangeVo>>();
        var snapshots = hisTasks
            .OrderBy(a => a.UpdateTime)
            .ThenBy(a => a.Id)
            .Select(his => (his.Id, Data: FlattenFormData(his.Variable)))
            .Where(item => item.Data is not null)
            .ToList();
        if (snapshots.Count == 0)
        {
            return result;
        }

        var fields = await LoadFormFieldsAsync(instanceId, ct);
        result[snapshots[0].Id] = [];
        for (var index = 1; index < snapshots.Count; index++)
        {
            result[snapshots[index].Id] = DiffFormData(snapshots[index - 1].Data!, snapshots[index].Data!, fields);
        }
        return result;
    }

    /// <summary>单据对应的表单字段元数据（路径 → 标题）；无单据或无表单时为空，标签回退字段路径</summary>
    private async Task<IReadOnlyList<FlowFormFieldVo>> LoadFormFieldsAsync(long instanceId, CancellationToken ct)
    {
        var formData = await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);
        if (formData is null)
        {
            return [];
        }

        // 字段元数据只取单据固化的版本行；缺失或不属于该表单时安全回退为路径标签，
        // 绝不使用表头当前版本，避免历史变更记录被贴上错误的新字段标题。
        var version = await fsql.Select<FlowFormVersionRecord>()
            .Where(a => a.Id == formData.FormVersionId && a.FormId == formData.FormId)
            .FirstAsync(ct);
        return WorkflowFormRuleValidator.ExtractFields(version?.FormContent);
    }

    /// <summary>取变量快照中的 formData 并拍平为路径 → 值（子表单用 parent.child）；无快照或无非对象 formData 返回 null</summary>
    private static Dictionary<string, JsonNode?>? FlattenFormData(string? variableJson)
    {
        if (string.IsNullOrWhiteSpace(variableJson))
        {
            return null;
        }

        var root = WorkflowVariables.Parse(variableJson);
        if (root[WorkflowVariables.FormData] is not JsonObject formData)
        {
            return null;
        }

        var result = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        FlattenObject(formData, null, result);
        return result;
    }

    private static void FlattenObject(JsonObject node, string? parent, Dictionary<string, JsonNode?> result)
    {
        foreach (var (key, child) in node)
        {
            var path = parent is null ? key : $"{parent}.{key}";
            if (child is JsonObject nested)
            {
                FlattenObject(nested, path, result);
                continue;
            }
            result[path] = child;
        }
    }

    /// <summary>对比两份 formData 快照：字段按表单顺序，表单外的键按路径排序追加；值相同不产生变更</summary>
    private static List<FlowHisTaskFieldChangeVo> DiffFormData(
        IReadOnlyDictionary<string, JsonNode?> previous,
        IReadOnlyDictionary<string, JsonNode?> current,
        IReadOnlyList<FlowFormFieldVo> fields)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var field in fields)
        {
            var path = field.Path ?? field.Field;
            if (string.IsNullOrWhiteSpace(path) || !labels.TryAdd(path, field.Title ?? field.Field ?? path))
            {
                continue;
            }
            order.Add(path);
        }

        foreach (var path in previous.Keys.Concat(current.Keys)
                     .Distinct(StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal))
        {
            if (labels.ContainsKey(path))
            {
                continue;
            }
            labels[path] = path;
            order.Add(path);
        }

        var changes = new List<FlowHisTaskFieldChangeVo>();
        foreach (var path in order)
        {
            var hasOld = previous.TryGetValue(path, out var oldValue);
            var hasNew = current.TryGetValue(path, out var newValue);
            if (hasOld && hasNew && JsonNode.DeepEquals(oldValue, newValue))
            {
                continue;
            }
            if (!hasOld && !hasNew)
            {
                continue;
            }
            changes.Add(new FlowHisTaskFieldChangeVo
            {
                Field = path,
                Label = labels[path],
                OldValue = hasOld ? FormatNode(oldValue) : null,
                NewValue = hasNew ? FormatNode(newValue) : null
            });
        }
        return changes;
    }

    private static string? FormatNode(JsonNode? node)
        => node is null ? null : WorkflowFormDataCells.Format(JsonSerializer.Deserialize<JsonElement>(node.ToJsonString()));
}

/// <summary>流程变量 Handler（源 instanceVariable：variableList + variable 原文）</summary>
public sealed class GetInstanceVariableQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetInstanceVariableQuery, InstanceVariableVo>
{
    public async ValueTask<InstanceVariableVo> Handle(GetInstanceVariableQuery query, CancellationToken cancellationToken)
    {
        var instance = await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope,
            query.InstanceId, "workflow:instance:list", WorkflowMessages.InstanceNotFound, cancellationToken);

        var items = new List<InstanceVariableItemVo>();
        if (!string.IsNullOrWhiteSpace(instance.Variable))
        {
            try
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(instance.Variable!);
                if (map is not null)
                {
                    items.AddRange(map.Select(pair => new InstanceVariableItemVo
                    {
                        Key = pair.Key,
                        Value = pair.Value
                    }));
                }
            }
            catch (JsonException)
            {
                // 变量非 JSON（历史脏数据）：仅回传原文，不阻断详情页
            }
        }

        return new InstanceVariableVo { VariableList = items, Variable = instance.Variable };
    }
}

/// <summary>复活候选节点 Handler：已结束实例所在定义的中间节点，供复活弹窗选择落点</summary>
public sealed class GetReviveTargetNodesQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetReviveTargetNodesQuery, IReadOnlyList<WorkflowNodeVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowNodeVo>> Handle(GetReviveTargetNodesQuery query,
        CancellationToken cancellationToken)
    {
        var instance = await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope,
            query.InstanceId, "workflow:instance:list", WorkflowMessages.InstanceNotFound, cancellationToken);

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == instance.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        return nodes
            .Where(node => node.NodeType == WorkflowNodeType.Between)
            .Select(GetNextNodeListQueryHandler.MapNode)
            .ToList();
    }
}

/// <summary>实例版本迁移选项 Handler：当前待办节点 + 同流程编码已发布版本的可映射节点</summary>
public sealed class GetFlowMigrateInfoQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowMigrateInfoQuery, FlowMigrateInfoVo>
{
    public async ValueTask<FlowMigrateInfoVo> Handle(GetFlowMigrateInfoQuery query,
        CancellationToken cancellationToken)
    {
        var instance = await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope,
            query.InstanceId, "workflow:instance:list", WorkflowMessages.InstanceNotFound, cancellationToken);
        var current = await fsql.Select<FlowDefinition>()
                          .Where(a => a.Id == instance.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
                          .FirstAsync(cancellationToken)
                      ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

        var tasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var versions = await fsql.Select<FlowDefinition>()
            .Where(a => a.FlowCode == current.FlowCode && a.Id != current.Id
                        && a.IsPublish == WorkflowPublishStatus.Published
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.Id)
            .ToListAsync(cancellationToken);

        var versionIds = versions.Select(version => version.Id).ToArray();
        var versionNodes = versionIds.Length == 0
            ? []
            : await fsql.Select<FlowNode>()
                .Where(a => versionIds.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
                .OrderBy(a => a.Id)
                .ToListAsync(cancellationToken);

        return new FlowMigrateInfoVo
        {
            InstanceId = instance.Id,
            DefinitionId = instance.DefinitionId,
            FlowCode = current.FlowCode,
            DefinitionVersion = instance.DefinitionVersion ?? current.Version,
            Nodes = tasks
                .GroupBy(task => task.NodeCode, StringComparer.Ordinal)
                .Select(group => new FlowMigrateNodeVo
                {
                    NodeCode = group.Key,
                    NodeName = group.First().NodeName
                })
                .ToList(),
            Versions = versions.Select(version => new FlowMigrateVersionVo
            {
                DefinitionId = version.Id,
                Version = version.Version,
                FlowName = version.FlowName,
                Nodes = versionNodes
                    .Where(node => node.DefinitionId == version.Id && IsTaskNode(node))
                    .Select(node => new FlowMigrateNodeVo
                    {
                        NodeCode = node.NodeCode,
                        NodeName = node.NodeName
                    })
                    .ToList()
            }).ToList()
        };
    }

    private static bool IsTaskNode(FlowNode node)
    {
        var kind = WorkflowNodeKindConfig.Parse(node);
        return node.NodeType == WorkflowNodeType.Between && (kind.IsApproval || kind.IsRecipient);
    }
}
