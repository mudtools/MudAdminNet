using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 事件等待记录查询公共件：条件装配（多值 OR、条件之间 AND）、定义/实例名回填、状态文案。
/// 定时扫描是否开启由执行端 <c>Scheduling:Jobs</c> 单一决定，本查询不再暴露"配置暗示"字段。
/// </summary>
internal static class FlowEventWaitReader
{
    public static async Task<ISelect<FlowEventWait>?> BuildSelectAsync(IFreeSql fsql, FlowEventWaitBo filter,
        CancellationToken ct, bool ignoreStatusFilter = false)
    {
        var select = fsql.Select<FlowEventWait>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1");

        if (!ignoreStatusFilter)
        {
            var statuses = WorkflowEventNames.ParseCsv(filter.Statuses).ToArray();
            if (statuses.Length > 0)
            {
                select = select.Where(a => statuses.Contains(a.Status));
            }
        }

        var eventTypes = WorkflowEventNames.ParseCsv(filter.EventTypes).ToArray();
        if (eventTypes.Length == 0 && filter.TimerOnly)
        {
            eventTypes = WorkflowEventNames.TimerEventTypes;
        }
        if (eventTypes.Length > 0)
        {
            select = select.Where(a => eventTypes.Contains(a.EventType));
        }

        if (!string.IsNullOrWhiteSpace(filter.FlowCode))
        {
            var flowCode = filter.FlowCode.Trim();
            var definitionIds = await fsql.Select<FlowDefinition>()
                .Where(d => d.FlowCode == flowCode && (d.DelFlag == null || d.DelFlag != "1"))
                .ToListAsync(d => d.Id, ct);
            if (definitionIds.Count == 0)
            {
                return null;
            }
            var ids = definitionIds.ToArray();
            select = select.Where(a => a.DefinitionId != null && ids.Contains(a.DefinitionId.Value));
        }

        if (!string.IsNullOrWhiteSpace(filter.BusinessId))
        {
            var businessId = filter.BusinessId.Trim();
            var instanceIds = await fsql.Select<FlowInstance>()
                .Where(i => i.BusinessId == businessId && (i.DelFlag == null || i.DelFlag != "1"))
                .ToListAsync(i => i.Id, ct);
            if (instanceIds.Count == 0)
            {
                return null;
            }
            var ids = instanceIds.ToArray();
            select = select.Where(a => a.InstanceId != null && ids.Contains(a.InstanceId.Value));
        }

        if (!string.IsNullOrWhiteSpace(filter.NodeCode))
        {
            var nodeCode = filter.NodeCode.Trim();
            select = select.Where(a => a.NodeCode == nodeCode);
        }
        if (!string.IsNullOrWhiteSpace(filter.EventName))
        {
            var eventName = filter.EventName.Trim();
            select = select.Where(a => a.EventName == eventName);
        }
        if (filter.NextTriggerAtFrom is { } from)
        {
            select = select.Where(a => a.NextTriggerAt != null && a.NextTriggerAt >= from);
        }
        if (filter.NextTriggerAtTo is { } to)
        {
            select = select.Where(a => a.NextTriggerAt != null && a.NextTriggerAt <= to);
        }

        return select;
    }

    /// <summary>批量回填流程名/业务主键（避免逐行查询）与展示文案</summary>
    public static async Task<IReadOnlyList<FlowEventWaitVo>> FillAsync(IFreeSql fsql, IReadOnlyList<FlowEventWaitVo> rows,
        CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return rows;
        }

        var definitionIds = rows.Where(row => row.DefinitionId.HasValue)
            .Select(row => row.DefinitionId!.Value).Distinct().ToArray();
        var flowNames = new Dictionary<long, string>();
        if (definitionIds.Length > 0)
        {
            var definitions = await fsql.Select<FlowDefinition>()
                .Where(d => definitionIds.Contains(d.Id) && (d.DelFlag == null || d.DelFlag != "1"))
                .ToListAsync(d => new { d.Id, d.FlowName }, ct);
            flowNames = definitions.ToDictionary(item => item.Id, item => item.FlowName);
        }

        var instanceIds = rows.Where(row => row.InstanceId.HasValue)
            .Select(row => row.InstanceId!.Value).Distinct().ToArray();
        var businessIds = new Dictionary<long, string>();
        if (instanceIds.Length > 0)
        {
            var instances = await fsql.Select<FlowInstance>()
                .Where(i => instanceIds.Contains(i.Id) && (i.DelFlag == null || i.DelFlag != "1"))
                .ToListAsync(i => new { i.Id, i.BusinessId }, ct);
            businessIds = instances.ToDictionary(item => item.Id, item => item.BusinessId);
        }

        foreach (var row in rows)
        {
            row.FlowName = row.DefinitionId is { } definitionId ? flowNames.GetValueOrDefault(definitionId) : null;
            row.BusinessId = row.InstanceId is { } instanceId ? businessIds.GetValueOrDefault(instanceId) : null;
            row.EventTypeName = WorkflowEventNames.EventTypeName(row.EventType);
            row.StatusName = WorkflowEventNames.StatusName(row.Status);
        }
        return rows;
    }
}

/// <summary>事件等待分页 Handler（对应源 GET /workflow/eventWait/list）</summary>
public sealed class GetFlowEventWaitListQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowEventWaitListQuery, PageResult<FlowEventWaitVo>>
{
    public async ValueTask<PageResult<FlowEventWaitVo>> Handle(GetFlowEventWaitListQuery query, CancellationToken cancellationToken)
    {
        var select = await FlowEventWaitReader.BuildSelectAsync(fsql, query.Filter, cancellationToken);
        if (select is null)
        {
            return PageResult.Build(Array.Empty<FlowEventWaitVo>(), 0);
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        var orders = OrderByMapper.Map<FlowEventWait>(pageRequest);
        if (orders.Count == 0)
        {
            select = select.OrderBy(a => a.NextTriggerAt).OrderBy(a => a.Id);
        }
        else
        {
            foreach (var order in orders)
            {
                select = select.OrderByPropertyName(order.Column, order.Ascending);
            }
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new FlowEventWaitVo
            {
                Id = a.Id,
                DefinitionId = a.DefinitionId,
                InstanceId = a.InstanceId,
                NodeCode = a.NodeCode,
                EventType = a.EventType,
                EventName = a.EventName,
                AttachedTaskId = a.AttachedTaskId,
                TriggerType = a.TriggerType,
                TriggerInterval = a.TriggerInterval,
                NextTriggerAt = a.NextTriggerAt,
                Timezone = a.Timezone,
                RepeatCount = a.RepeatCount,
                MaxRepeatCount = a.MaxRepeatCount,
                Status = a.Status,
                RetryCount = a.RetryCount,
                MaxRetryCount = a.MaxRetryCount,
                RetryAt = a.RetryAt,
                Payload = a.Payload,
                LastError = a.LastError,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime
            }, cancellationToken);

        var filled = await FlowEventWaitReader.FillAsync(fsql, rows, cancellationToken);
        return PageResult.Build(filled.ToList(), total);
    }
}

/// <summary>各状态计数 Handler（对应源 GET /workflow/eventWait/summary）</summary>
public sealed class GetFlowEventWaitSummaryQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowEventWaitSummaryQuery, IReadOnlyDictionary<string, long>>
{
    public async ValueTask<IReadOnlyDictionary<string, long>> Handle(GetFlowEventWaitSummaryQuery query,
        CancellationToken cancellationToken)
    {
        var summary = WorkflowEventNames.SummaryStatuses
            .ToDictionary(status => status.ToLowerInvariant(), _ => 0L, StringComparer.OrdinalIgnoreCase);

        var select = await FlowEventWaitReader.BuildSelectAsync(fsql, query.Filter, cancellationToken, ignoreStatusFilter: true);
        if (select is null)
        {
            return summary;
        }

        // 一次分组查询取全部状态计数，避免逐状态重复解析定义/实例过滤条件
        var counts = await select
            .GroupBy(a => a.Status)
            .ToListAsync(g => new { g.Key, Count = g.Count() }, cancellationToken);
        foreach (var item in counts)
        {
            summary[item.Key.ToLowerInvariant()] = item.Count;
        }
        return summary;
    }
}

/// <summary>事件等待详情 Handler（对应源 GET /workflow/eventWait/{id}）</summary>
public sealed class GetFlowEventWaitDetailQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowEventWaitDetailQuery, FlowEventWaitVo?>
{
    public async ValueTask<FlowEventWaitVo?> Handle(GetFlowEventWaitDetailQuery query, CancellationToken cancellationToken)
    {
        var wait = await fsql.Select<FlowEventWait>()
            .Where(a => a.Id == query.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(cancellationToken);
        if (wait is null)
        {
            return null;
        }

        var vo = new FlowEventWaitVo
        {
            Id = wait.Id,
            DefinitionId = wait.DefinitionId,
            InstanceId = wait.InstanceId,
            NodeCode = wait.NodeCode,
            EventType = wait.EventType,
            EventName = wait.EventName,
            AttachedTaskId = wait.AttachedTaskId,
            TriggerType = wait.TriggerType,
            TriggerInterval = wait.TriggerInterval,
            NextTriggerAt = wait.NextTriggerAt,
            Timezone = wait.Timezone,
            RepeatCount = wait.RepeatCount,
            MaxRepeatCount = wait.MaxRepeatCount,
            Status = wait.Status,
            RetryCount = wait.RetryCount,
            MaxRetryCount = wait.MaxRetryCount,
            RetryAt = wait.RetryAt,
            Payload = wait.Payload,
            LastError = wait.LastError,
            CreateTime = wait.CreateTime,
            UpdateTime = wait.UpdateTime
        };
        var filled = await FlowEventWaitReader.FillAsync(fsql, [vo], cancellationToken);
        return filled[0];
    }
}

/// <summary>兼容旧端点（/workflow/event/wait/list）：实例/事件类型/状态过滤，按 id 倒序</summary>
public sealed class GetFlowEventWaitPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowEventWaitPageQuery, PageResult<FlowEventWaitVo>>
{
    public async ValueTask<PageResult<FlowEventWaitVo>> Handle(GetFlowEventWaitPageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowEventWait>()
            .Where(a => a.DelFlag == null || a.DelFlag != "1")
            .WhereIf(query.InstanceId.HasValue, a => a.InstanceId == query.InstanceId!.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(query.EventType), a => a.EventType == query.EventType)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status);

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            var instanceIds = await fsql.Select<FlowInstance, FlowInstanceBizExt>()
                .LeftJoin((fi, biz) => biz.InstanceId == fi.Id)
                .Where((fi, biz) => (fi.DelFlag == null || fi.DelFlag != "1")
                                    && (fi.BusinessId.Contains(keyword)
                                        || (biz.BusinessTitle != null && biz.BusinessTitle.Contains(keyword))))
                .ToListAsync((fi, biz) => fi.Id, cancellationToken);

            select = instanceIds.Count > 0
                ? select.Where(a =>
                    (a.InstanceId != null && instanceIds.Contains(a.InstanceId.Value))
                    || (a.EventName != null && a.EventName.Contains(keyword))
                    || (a.NodeCode != null && a.NodeCode.Contains(keyword)))
                : select.Where(a =>
                    (a.EventName != null && a.EventName.Contains(keyword))
                    || (a.NodeCode != null && a.NodeCode.Contains(keyword)));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowEventWait>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new FlowEventWaitVo
            {
                Id = a.Id,
                DefinitionId = a.DefinitionId,
                InstanceId = a.InstanceId,
                NodeCode = a.NodeCode,
                EventType = a.EventType,
                EventName = a.EventName,
                AttachedTaskId = a.AttachedTaskId,
                TriggerType = a.TriggerType,
                TriggerInterval = a.TriggerInterval,
                NextTriggerAt = a.NextTriggerAt,
                Timezone = a.Timezone,
                RepeatCount = a.RepeatCount,
                MaxRepeatCount = a.MaxRepeatCount,
                Status = a.Status,
                RetryCount = a.RetryCount,
                MaxRetryCount = a.MaxRetryCount,
                RetryAt = a.RetryAt,
                Payload = a.Payload,
                LastError = a.LastError,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}
