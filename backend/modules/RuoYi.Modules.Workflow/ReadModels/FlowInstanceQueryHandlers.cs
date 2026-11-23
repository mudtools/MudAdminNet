using System.Text.Json;

using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.ReadModels;

/// <summary>
/// 流程实例分页 Handler（对应源 FlwInstanceServiceImpl.buildQueryWrapper + pageBy*）：
/// 定义信息与业务扩展经 left join 输出；运行中/已结束按状态集合过滤；"我发起的"按 create_by 过滤。
/// </summary>
public sealed class GetFlowInstancePageQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetFlowInstancePageQuery, PageResult<FlowInstanceVo>>
{
    public async ValueTask<PageResult<FlowInstanceVo>> Handle(GetFlowInstancePageQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        var select = fsql.Select<FlowInstance, FlowDefinition, FlowInstanceBizExt>()
            .LeftJoin((fi, fd, biz) => fd.Id == fi.DefinitionId)
            .LeftJoin((fi, fd, biz) => biz.InstanceId == fi.Id)
            .Where((fi, fd, biz) => fi.DelFlag == null || fi.DelFlag != "1");

        switch (query.Scope)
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
                var userId = currentUser.UserId;
                select = select.Where((fi, fd, biz) => fi.CreateBy == userId);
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
        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim();
            select = select.Where((fi, fd, biz) =>
                fi.BusinessId.Contains(keyword) ||
                (biz.BusinessTitle != null && biz.BusinessTitle.Contains(keyword)) ||
                (biz.BusinessCode != null && biz.BusinessCode.Contains(keyword)) ||
                fd.FlowName.Contains(keyword) ||
                fd.FlowCode.Contains(keyword));
        }
        if (filter.CreateByIds is { Length: > 0 } createByIds)
        {
            select = select.Where((fi, fd, biz) => fi.CreateBy != null && createByIds.Contains(fi.CreateBy.Value));
        }
        if (!string.IsNullOrWhiteSpace(filter.Category) && long.TryParse(filter.Category, out var categoryId))
        {
            var categoryIds = await FlowDefinitionProjection.ExpandCategoryIdsAsync(fsql, categoryId, cancellationToken);
            select = select.Where((fi, fd, biz) => fd.Category != null && categoryIds.Contains(fd.Category));
        }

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
