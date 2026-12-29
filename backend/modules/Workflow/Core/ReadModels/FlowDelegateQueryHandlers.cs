using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>委托代理分页 Handler（用户昵称经目录端口，分类/定义名称按范围批量回填）</summary>
public sealed class GetFlowDelegatePageQueryHandler(
    IFreeSql fsql,
    ISystemDirectory directory,
    TimeProvider timeProvider,
    ICurrentUser currentUser)
    : IQueryHandler<GetFlowDelegatePageQuery, PageResult<FlowDelegateVo>>
{
    public async ValueTask<PageResult<FlowDelegateVo>> Handle(GetFlowDelegatePageQuery query,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowDelegation>().Where(a => a.DelFlag == null || a.DelFlag != "1");
        if (FlowDelegateAccess.ReadOwner(currentUser) is { } ownerId)
        {
            select = select.Where(a => a.DelegatorId == ownerId);
        }
        if (query.Enabled is { } enabled)
        {
            select = select.Where(a => a.Enabled == enabled);
        }
        if (!string.IsNullOrWhiteSpace(query.ScopeType))
        {
            var scope = WorkflowDelegateScope.Normalize(query.ScopeType);
            select = select.Where(a => a.ScopeType == scope);
        }
        if (query.DelegatorId is { } delegatorId)
        {
            select = select.Where(a => a.DelegatorId == delegatorId);
        }
        if (query.DelegateId is { } delegateId)
        {
            select = select.Where(a => a.DelegateId == delegateId);
        }
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            select = select.Where(a => a.Remark != null && a.Remark.Contains(keyword));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.StartAt).OrderByDescending(a => a.Id);
        foreach (var order in OrderByMapper.Map<FlowDelegation>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(cancellationToken);
        var vos = rows.Select(ToVo).ToList();
        await FillNamesAsync(fsql, directory, timeProvider, vos, cancellationToken);
        return PageResult.Build(vos, total);
    }

    internal static FlowDelegateVo ToVo(FlowDelegation entity) => new()
    {
        Id = entity.Id,
        DelegatorId = entity.DelegatorId,
        DelegateId = entity.DelegateId,
        ScopeType = entity.ScopeType,
        ScopeId = entity.ScopeId,
        StartAt = entity.StartAt,
        EndAt = entity.EndAt,
        Enabled = entity.Enabled,
        Remark = entity.Remark,
        CreateTime = entity.CreateTime
    };

    /// <summary>批量回填用户昵称、范围名称与当前生效状态</summary>
    internal static async Task FillNamesAsync(IFreeSql fsql, ISystemDirectory directory, TimeProvider timeProvider,
        IReadOnlyCollection<FlowDelegateVo> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var userIds = rows.Select(a => a.DelegatorId).Concat(rows.Select(a => a.DelegateId)).Distinct().ToArray();
        var userNames = await directory.GetUserNamesAsync(userIds, ct);
        var categoryIds = rows.Where(a => a.ScopeType == WorkflowDelegateScope.Category && a.ScopeId.HasValue)
            .Select(a => a.ScopeId!.Value).Distinct().ToArray();
        var definitionIds = rows.Where(a => a.ScopeType == WorkflowDelegateScope.Definition && a.ScopeId.HasValue)
            .Select(a => a.ScopeId!.Value).Distinct().ToArray();
        var categoryNames = categoryIds.Length == 0
            ? new Dictionary<long, string>()
            : (await fsql.Select<FlowCategory>()
                    .Where(a => categoryIds.Contains(a.CategoryId))
                    .ToListAsync(a => new { a.CategoryId, a.CategoryName }, ct))
                .ToDictionary(a => a.CategoryId, a => a.CategoryName);
        var definitionNames = definitionIds.Length == 0
            ? new Dictionary<long, string>()
            : (await fsql.Select<FlowDefinition>()
                    .Where(a => definitionIds.Contains(a.Id))
                    .ToListAsync(a => new { a.Id, a.FlowName }, ct))
                .ToDictionary(a => a.Id, a => a.FlowName);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (var row in rows)
        {
            row.DelegatorName = userNames.GetValueOrDefault(row.DelegatorId);
            row.DelegateName = userNames.GetValueOrDefault(row.DelegateId);
            row.ScopeName = row.ScopeType switch
            {
                WorkflowDelegateScope.Category when row.ScopeId.HasValue =>
                    categoryNames.GetValueOrDefault(row.ScopeId.Value),
                WorkflowDelegateScope.Definition when row.ScopeId.HasValue =>
                    definitionNames.GetValueOrDefault(row.ScopeId.Value),
                _ => null
            };
            row.Active = row.Enabled == 1 && row.StartAt <= now && row.EndAt > now;
        }
    }
}

/// <summary>委托代理详情 Handler</summary>
public sealed class GetFlowDelegateQueryHandler(IFreeSql fsql, ISystemDirectory directory,
    TimeProvider timeProvider, ICurrentUser currentUser) : IQueryHandler<GetFlowDelegateQuery, FlowDelegateVo?>
{
    public async ValueTask<FlowDelegateVo?> Handle(GetFlowDelegateQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<FlowDelegation>()
            .Where(a => a.Id == query.Id && (a.DelFlag == null || a.DelFlag != "1"));
        if (FlowDelegateAccess.ReadOwner(currentUser) is { } ownerId)
        {
            select = select.Where(a => a.DelegatorId == ownerId);
        }
        var entity = await select.FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var vo = GetFlowDelegatePageQueryHandler.ToVo(entity);
        await GetFlowDelegatePageQueryHandler.FillNamesAsync(fsql, directory, timeProvider, [vo],
            cancellationToken);
        return vo;
    }
}
