using Mediator;

using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Domain;
using MudAdmin.Modules.OrgSync.Dtos;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.OrgSync.ReadModels;

/// <summary>同步源列表（管理端）。</summary>
public sealed record ListOrgSyncSourcesQuery(bool? EnabledOnly) : IQuery<IReadOnlyList<OrgSyncSourceVo>>;

/// <summary>同步源详情（不下发凭据）。</summary>
public sealed record GetOrgSyncSourceQuery(long SourceId) : IQuery<OrgSyncSourceVo?>;

/// <summary>运行记录分页。</summary>
public sealed record ListOrgSyncRunsQuery(long? SourceId, int PageNum, int PageSize)
    : IQuery<PageResult<OrgSyncRunVo>>;

/// <summary>运行详情。</summary>
public sealed record GetOrgSyncRunDetailQuery(long RunId) : IQuery<OrgSyncRunVo?>;

/// <summary>运行明细日志。</summary>
public sealed record ListOrgSyncItemLogsQuery(long RunId) : IQuery<IReadOnlyList<OrgSyncItemLogVo>>;

/// <summary>
/// 同步读模型查询处理器：只读、无副作用；统一不叠加数据权限（同步配置属全局资源，由控制器授权码收口）。
/// </summary>
public sealed class OrgSyncQueryHandlers(
    IOrgSyncSourceRepository sourceRepository,
    IOrgSyncRunRepository runRepository) :
    IQueryHandler<ListOrgSyncSourcesQuery, IReadOnlyList<OrgSyncSourceVo>>,
    IQueryHandler<GetOrgSyncSourceQuery, OrgSyncSourceVo?>,
    IQueryHandler<ListOrgSyncRunsQuery, PageResult<OrgSyncRunVo>>,
    IQueryHandler<GetOrgSyncRunDetailQuery, OrgSyncRunVo?>,
    IQueryHandler<ListOrgSyncItemLogsQuery, IReadOnlyList<OrgSyncItemLogVo>>
{
    public async ValueTask<IReadOnlyList<OrgSyncSourceVo>> Handle(ListOrgSyncSourcesQuery query,
        CancellationToken cancellationToken)
    {
        var sources = await sourceRepository.ListAsync(query.EnabledOnly, cancellationToken);
        return [.. sources.Select(ToVo)];
    }

    public async ValueTask<OrgSyncSourceVo?> Handle(GetOrgSyncSourceQuery query, CancellationToken cancellationToken)
    {
        var source = await sourceRepository.GetByIdAsync(query.SourceId, cancellationToken);
        return source is null ? null : ToVo(source);
    }

    public async ValueTask<PageResult<OrgSyncRunVo>> Handle(ListOrgSyncRunsQuery query,
        CancellationToken cancellationToken)
    {
        var runs = await runRepository.ListAsync(query.SourceId, query.PageNum, query.PageSize, cancellationToken);
        return new PageResult<OrgSyncRunVo>([.. runs.Select(ToVo)], runs.Count);
    }

    public async ValueTask<OrgSyncRunVo?> Handle(GetOrgSyncRunDetailQuery query, CancellationToken cancellationToken)
    {
        var run = await runRepository.GetByIdAsync(query.RunId, cancellationToken);
        return run is null ? null : ToVo(run);
    }

    public async ValueTask<IReadOnlyList<OrgSyncItemLogVo>> Handle(ListOrgSyncItemLogsQuery query,
        CancellationToken cancellationToken)
    {
        var logs = await runRepository.ListLogsAsync(query.RunId, cancellationToken);
        return [.. logs.Select(ToVo)];
    }

    private static OrgSyncSourceVo ToVo(OrgSyncSource source) => new(
        source.Id,
        source.Source,
        source.KeyName,
        source.DisplayName,
        source.IsEnabled,
        source.SyncDepts,
        source.SyncUsers,
        source.ScopeConfig,
        source.CreateTime,
        source.UpdateTime);

    private static OrgSyncRunVo ToVo(OrgSyncRun run) => new(
        run.Id,
        run.SourceId,
        run.TriggerType,
        run.DryRun,
        run.Status,
        run.StartedAt,
        run.FinishedAt,
        run.TotalCountsJson,
        run.ResultCountsJson,
        run.ErrorMessage);

    private static OrgSyncItemLogVo ToVo(OrgSyncItemLog log) => new(
        log.Id,
        log.RunId,
        log.Phase,
        log.Action,
        log.ObjectKey,
        log.SubjectId,
        log.SubjectName,
        log.Message,
        log.Result);
}
