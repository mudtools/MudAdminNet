using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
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

/// <summary>流程触发器详情 Handler（密钥不回显）</summary>
public sealed class GetFlowTriggerQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowTriggerQuery, FlowTriggerVo?>
{
    public async ValueTask<FlowTriggerVo?> Handle(GetFlowTriggerQuery query, CancellationToken cancellationToken)
    {
        var vo = await fsql.Select<FlowTrigger>()
            .Where(a => a.Id == query.Id)
            .FirstAsync(a => new FlowTriggerVo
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
        if (vo is not null)
        {
            await GetFlowTriggerPageQueryHandler.FillFlowNamesAsync(fsql, [vo], cancellationToken);
        }
        return vo;
    }
}

/// <summary>触发器执行记录分页 Handler（按创建时间倒序；触发器删除后记录保留可查）</summary>
public sealed class GetFlowTriggerRecordPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowTriggerRecordPageQuery, PageResult<FlowTriggerRecordVo>>
{
    public async ValueTask<PageResult<FlowTriggerRecordVo>> Handle(GetFlowTriggerRecordPageQuery query,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowTriggerRecord>()
            .Where(a => a.TriggerId == query.TriggerId)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowTriggerRecord>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new FlowTriggerRecordVo
            {
                Id = a.Id,
                TriggerId = a.TriggerId,
                SourceType = a.SourceType,
                DedupeKey = a.DedupeKey,
                Status = a.Status,
                InstanceId = a.InstanceId,
                Error = a.Error,
                RetryCount = a.RetryCount,
                NextRetryAt = a.NextRetryAt,
                Payload = a.Payload,
                CreateTime = a.CreateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>流程连接器分页 Handler（密钥不回显，仅给出是否已配置）</summary>
public sealed class GetFlowConnectorPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowConnectorPageQuery, PageResult<FlowConnectorVo>>
{
    public async ValueTask<PageResult<FlowConnectorVo>> Handle(GetFlowConnectorPageQuery query,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowConnector>().Where(a => a.DelFlag == null || a.DelFlag != "1");
        if (query.Enabled is { } enabled)
        {
            select = select.Where(a => a.Enabled == enabled);
        }
        if (!string.IsNullOrWhiteSpace(query.CredentialType))
        {
            select = select.Where(a => a.CredentialType == query.CredentialType);
        }
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            select = select.Where(a =>
                a.Code.Contains(keyword) || a.Name.Contains(keyword) || a.BaseUrl.Contains(keyword));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowConnector>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new FlowConnectorVo
            {
                Id = a.Id,
                Code = a.Code,
                Name = a.Name,
                BaseUrl = a.BaseUrl,
                Method = a.Method,
                Headers = a.Headers,
                TimeoutMs = a.TimeoutMs,
                RetryCount = a.RetryCount,
                CredentialType = a.CredentialType,
                HasCredentialSecret = a.CredentialSecret != null && a.CredentialSecret != "",
                Signature = a.Signature,
                Enabled = a.Enabled,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>流程连接器详情 Handler（密钥不回显）</summary>
public sealed class GetFlowConnectorQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowConnectorQuery, FlowConnectorVo?>
{
    public async ValueTask<FlowConnectorVo?> Handle(GetFlowConnectorQuery query, CancellationToken cancellationToken)
        => await fsql.Select<FlowConnector>()
            .Where(a => a.Id == query.Id)
            .FirstAsync(a => new FlowConnectorVo
            {
                Id = a.Id,
                Code = a.Code,
                Name = a.Name,
                BaseUrl = a.BaseUrl,
                Method = a.Method,
                Headers = a.Headers,
                TimeoutMs = a.TimeoutMs,
                RetryCount = a.RetryCount,
                CredentialType = a.CredentialType,
                HasCredentialSecret = a.CredentialSecret != null && a.CredentialSecret != "",
                Signature = a.Signature,
                Enabled = a.Enabled,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);
}

/// <summary>启用中的连接器选项 Handler（设计器自动化动作引用）</summary>
public sealed class GetFlowConnectorOptionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowConnectorOptionsQuery, IReadOnlyList<FlowConnectorOptionVo>>
{
    public async ValueTask<IReadOnlyList<FlowConnectorOptionVo>> Handle(GetFlowConnectorOptionsQuery query,
        CancellationToken cancellationToken)
        => await fsql.Select<FlowConnector>()
            .Where(a => a.Enabled == 1)
            .OrderBy(a => a.Name)
            .ToListAsync(a => new FlowConnectorOptionVo
            {
                Code = a.Code,
                Name = a.Name,
                Method = a.Method,
                BaseUrl = a.BaseUrl
            }, cancellationToken);
}
