using System.Globalization;
using System.Text.Json;

using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Directory;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.ReadModels;

/// <summary>
/// 流程实例读侧公共构件（源 FlwInstanceServiceImpl.buildQueryWrapper）：
/// 分页与导出共用同一 join/筛选口径，保证导出结果与列表所见一致。
/// </summary>
internal static class FlowInstanceProjection
{
    public static async Task<ISelect<FlowInstance, FlowDefinition, FlowInstanceBizExt>> BuildAsync(
        IFreeSql fsql, FlowInstanceBo filter, FlowInstanceScope scope, long? currentUserId, CancellationToken ct)
    {
        var select = fsql.Select<FlowInstance, FlowDefinition, FlowInstanceBizExt>()
            .LeftJoin((fi, fd, biz) => fd.Id == fi.DefinitionId)
            .LeftJoin((fi, fd, biz) => biz.InstanceId == fi.Id)
            .Where((fi, fd, biz) => fi.DelFlag == null || fi.DelFlag != "1");

        switch (scope)
        {
            case FlowInstanceScope.Running:
                var running = WorkflowStatus.Running;
                select = select.Where((fi, fd, biz) => running.Contains(fi.FlowStatus));
                break;
            case FlowInstanceScope.Finished:
                var finished = WorkflowStatus.Finished;
                select = select.Where((fi, fd, biz) => finished.Contains(fi.FlowStatus));
                break;
            case FlowInstanceScope.Current:
                select = select.Where((fi, fd, biz) => fi.CreateBy == currentUserId);
                break;
        }

        if (!string.IsNullOrWhiteSpace(filter.NodeName))
        {
            select = select.Where((fi, fd, biz) => fi.NodeName!.Contains(filter.NodeName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowName))
        {
            select = select.Where((fi, fd, biz) => fd.FlowName.Contains(filter.FlowName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowCode))
        {
            select = select.Where((fi, fd, biz) => fd.FlowCode.Contains(filter.FlowCode!));
        }
        if (!string.IsNullOrWhiteSpace(filter.BusinessId))
        {
            select = select.Where((fi, fd, biz) => fi.BusinessId == filter.BusinessId);
        }
        if (filter.CreateByIds is { Length: > 0 } createByIds)
        {
            select = select.Where((fi, fd, biz) => fi.CreateBy != null && createByIds.Contains(fi.CreateBy.Value));
        }
        if (!string.IsNullOrWhiteSpace(filter.Category) && long.TryParse(filter.Category, out var categoryId))
        {
            var categoryIds = await FlowDefinitionProjection.ExpandCategoryIdsAsync(fsql, categoryId, ct);
            select = select.Where((fi, fd, biz) => fd.Category != null && categoryIds.Contains(fd.Category));
        }
        // 在线表单筛选：仅定义级绑定（节点级表单无法经单列表达，与列表「表单」列同口径）
        if (!string.IsNullOrWhiteSpace(filter.FormPath))
        {
            var formPath = filter.FormPath.Trim();
            select = select.Where((fi, fd, biz) =>
                fd.FormCustom == WorkflowFormRules.FormCustomY && fd.FormPath == formPath);
        }

        return select;
    }

    /// <summary>
    /// 批量回填定义级在线表单名称：只解析 FormCustom=Y 且 FormPath 可转为 flow_form.id 的绑定，
    /// 一次 IN 查询 flow_form，避免逐行 N+1。
    /// </summary>
    public static async Task<IReadOnlyDictionary<long, string>> LoadOnlineFormNameMapAsync(IFreeSql fsql,
        IEnumerable<(string? FormCustom, string? FormPath)> bindings, CancellationToken ct)
    {
        var formIds = bindings
            .Select(binding => WorkflowFormBinding.Resolve(null, null, null, null, binding.FormCustom, binding.FormPath))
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
public sealed class GetFlowInstancePageQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetFlowInstancePageQuery, PageResult<FlowInstanceVo>>
{
    public async ValueTask<PageResult<FlowInstanceVo>> Handle(GetFlowInstancePageQuery query, CancellationToken cancellationToken)
    {
        var select = await FlowInstanceProjection.BuildAsync(fsql, query.Filter, query.Scope,
            currentUser.UserId, cancellationToken);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select
            .OrderByDescending((fi, fd, biz) => fi.CreateTime)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync((fi, fd, biz) => new FlowInstanceVo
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
                FormCustom = fd.FormCustom,
                FormPath = fd.FormPath,
                Category = fd.Category,
                BusinessCode = biz.BusinessCode,
                BusinessTitle = biz.BusinessTitle
            }, cancellationToken);

        await FillCurrentTaskIdsAsync(fsql, rows, cancellationToken);

        var formNames = await FlowInstanceProjection.LoadOnlineFormNameMapAsync(fsql,
            rows.Select(row => (row.FormCustom, row.FormPath)), cancellationToken);
        foreach (var row in rows)
        {
            var binding = WorkflowFormBinding.Resolve(null, null, null, null, row.FormCustom, row.FormPath);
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
    IFreeSql fsql, ICurrentUser currentUser, ISystemDirectory directory)
    : IQueryHandler<GetFlowInstanceExportQuery, IReadOnlyList<FlowInstanceExportVo>>
{
    public async ValueTask<IReadOnlyList<FlowInstanceExportVo>> Handle(GetFlowInstanceExportQuery query,
        CancellationToken cancellationToken)
    {
        var select = await FlowInstanceProjection.BuildAsync(fsql, query.Filter, query.Scope,
            currentUser.UserId, cancellationToken);
        var rows = await select
            .OrderByDescending((fi, fd, biz) => fi.CreateTime)
            .ToListAsync((fi, fd, biz) => new
            {
                fi.CreateTime,
                fi.NodeName,
                fi.FlowStatus,
                fi.CreateBy,
                fd.FlowName,
                fd.FlowCode,
                fd.Version,
                fd.FormCustom,
                fd.FormPath,
                biz.BusinessTitle
            }, cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var formNames = await FlowInstanceProjection.LoadOnlineFormNameMapAsync(fsql,
            rows.Select(row => (row.FormCustom, row.FormPath)), cancellationToken);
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
            var binding = WorkflowFormBinding.Resolve(null, null, null, null, row.FormCustom, row.FormPath);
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
/// 实例列表「表单」筛选选项 Handler：扫描定义级在线表单绑定（FormCustom=Y 且 FormPath 可解析为 flow_form.id），
/// 去重后按表单名称排序；选项值与分页 FormPath 筛选同口径。
/// </summary>
public sealed class GetFlowInstanceFormOptionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowInstanceFormOptionsQuery, IReadOnlyList<FlowFormOptionVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormOptionVo>> Handle(GetFlowInstanceFormOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var formIds = (await fsql.Select<FlowDefinition>()
                .Where(fd => fd.FormCustom == WorkflowFormRules.FormCustomY && fd.FormPath != null)
                .ToListAsync(fd => new { fd.FormPath }, cancellationToken))
            .Select(binding => long.TryParse(binding.FormPath, out var id) ? id : 0)
            .Where(id => id > 0)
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
public sealed class GetFlowInstanceByBusinessIdQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowInstanceByBusinessIdQuery, FlowInstanceVo?>
{
    public async ValueTask<FlowInstanceVo?> Handle(GetFlowInstanceByBusinessIdQuery query, CancellationToken cancellationToken)
    {
        return await fsql.Select<FlowInstance, FlowDefinition, FlowInstanceBizExt>()
                      .LeftJoin((fi, fd, biz) => fd.Id == fi.DefinitionId)
                      .LeftJoin((fi, fd, biz) => biz.InstanceId == fi.Id)
                      .Where((fi, fd, biz) => (fi.DelFlag == null || fi.DelFlag != "1")
                                              && fi.BusinessId == query.BusinessId)
                      .FirstAsync((fi, fd, biz) => new FlowInstanceVo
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
                          FormCustom = fd.FormCustom,
                          FormPath = fd.FormPath,
                          Category = fd.Category,
                          BusinessCode = biz.BusinessCode,
                          BusinessTitle = biz.BusinessTitle
                      }, cancellationToken);
    }
}

/// <summary>
/// 流程轨迹 Handler（源 flowHisTaskList(instanceId, businessId)）：
/// 先运行中待办任务（附办理人），再历史任务（按办结时间倒序）；返回 { list, instanceId }。
/// </summary>
public sealed class GetFlowHisTaskTimelineQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowHisTaskTimelineQuery, FlowHisTaskTimelineVo>
{
    public async ValueTask<FlowHisTaskTimelineVo> Handle(GetFlowHisTaskTimelineQuery query, CancellationToken cancellationToken)
    {
        if (query.InstanceId is null && string.IsNullOrWhiteSpace(query.BusinessId))
        {
            throw new DomainException("流程实例 ID 和业务 ID 不能同时为空");
        }

        var instance = query.InstanceId is { } instanceId
            ? await fsql.Select<FlowInstance>()
                .Where(a => a.Id == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
                .FirstAsync(cancellationToken)
            : await fsql.Select<FlowInstance>()
                .Where(a => a.BusinessId == query.BusinessId! && (a.DelFlag == null || a.DelFlag != "1"))
                .FirstAsync(cancellationToken);

        if (instance is null
            || (!string.IsNullOrWhiteSpace(query.BusinessId) && instance.BusinessId != query.BusinessId))
        {
            throw new DomainException(WorkflowMessages.InstanceNotFound);
        }

        var timeline = new List<FlowHisTaskVo>();

        // 运行中任务：状态列保留任务自身 flow_status（pending/back），不覆盖成实例状态
        var runningTasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        if (runningTasks.Count > 0)
        {
            var taskIds = runningTasks.Select(a => a.Id).ToArray();
            var users = await fsql.Select<FlowUser>()
                .Where(a => taskIds.Contains(a.Associated) && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(cancellationToken);
            var usersByTask = users.Where(a => a.Associated > 0)
                .GroupBy(a => a.Associated)
                .ToDictionary(group => group.Key, group => string.Join(",",
                    group.Select(user => user.ProcessedBy).Where(id => !string.IsNullOrWhiteSpace(id))));

            foreach (var task in runningTasks)
            {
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
                    FormCustom = task.FormCustom,
                    FormPath = task.FormPath,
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
        foreach (var his in hisTasks)
        {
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
                FormCustom = his.FormCustom,
                FormPath = his.FormPath,
                RunDuration = WorkflowDuration.Format(his.CreateTime, his.UpdateTime)
            });
        }

        return new FlowHisTaskTimelineVo { List = timeline, InstanceId = instance.Id };
    }
}

/// <summary>流程变量 Handler（源 instanceVariable：variableList + variable 原文）</summary>
public sealed class GetInstanceVariableQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetInstanceVariableQuery, InstanceVariableVo>
{
    public async ValueTask<InstanceVariableVo> Handle(GetInstanceVariableQuery query, CancellationToken cancellationToken)
    {
        var instance = await fsql.Select<FlowInstance>()
                           .Where(a => a.Id == query.InstanceId && (a.DelFlag == null || a.DelFlag != "1"))
                           .FirstAsync(cancellationToken)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);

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
