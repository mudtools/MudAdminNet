using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>流程触发器分页 Handler；FlowCode/FlowName 按定义 id 批量回填，避免联表排序歧义</summary>
public sealed class GetFlowTriggerPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowTriggerPageQuery, PageResult<FlowTriggerVo>>
{
    public async ValueTask<PageResult<FlowTriggerVo>> Handle(GetFlowTriggerPageQuery query,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowTrigger>().Where(a => a.DelFlag == null || a.DelFlag != "1");
        if (!string.IsNullOrWhiteSpace(query.SourceType))
        {
            select = select.Where(a => a.SourceType == query.SourceType);
        }
        if (query.Enabled is { } enabled)
        {
            select = select.Where(a => a.Enabled == enabled);
        }
        if (query.DefinitionId is { } definitionId)
        {
            select = select.Where(a => a.DefinitionId == definitionId);
        }
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            select = select.Where(a =>
                a.Code.Contains(keyword) || a.Name.Contains(keyword) ||
                (a.EventKey != null && a.EventKey.Contains(keyword)));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowTrigger>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new FlowTriggerVo
            {
                Id = a.Id,
                Code = a.Code,
                Name = a.Name,
                SourceType = a.SourceType,
                EventKey = a.EventKey,
                Filter = a.Filter,
                DefinitionId = a.DefinitionId,
                VersionPolicy = a.VersionPolicy,
                DefinitionVersion = a.DefinitionVersion,
                InputMapping = a.InputMapping,
                DedupeKey = a.DedupeKey,
                HasWebhookSecret = a.WebhookSecret != null && a.WebhookSecret != "",
                TimerCron = a.TimerCron,
                TimerTimezone = a.TimerTimezone,
                NextFireAt = a.NextFireAt,
                Enabled = a.Enabled,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

        await FillFlowNamesAsync(fsql, rows, cancellationToken);
        return PageResult.Build(rows, total);
    }

    /// <summary>批量回填绑定流程的编码与名称</summary>
    internal static async Task FillFlowNamesAsync(IFreeSql fsql, IReadOnlyCollection<FlowTriggerVo> rows,
        CancellationToken ct)
    {
        var ids = rows.Select(a => a.DefinitionId).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var definitions = await fsql.Select<FlowDefinition>()
            .Where(a => ids.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.FlowCode, a.FlowName }, ct);
        var map = definitions.ToDictionary(a => a.Id);
        foreach (var row in rows)
        {
            if (map.TryGetValue(row.DefinitionId, out var definition))
            {
                row.FlowCode = definition.FlowCode;
                row.FlowName = definition.FlowName;
            }
        }
    }
}
