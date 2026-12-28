using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>MCP 服务分页与详情；仅返回 Header 名称，不返回 Header 明文字段。</summary>
public sealed class GetSysAiMcpServerPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiMcpServerPageQuery, PageResult<SysAiMcpServerVo>>
{
    public async ValueTask<PageResult<SysAiMcpServerVo>> Handle(GetSysAiMcpServerPageQuery query,
        CancellationToken cancellationToken)
    {
        var filter = query.Query;
        var select = fsql.Select<SysAiMcpServer>()
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Name), a => a.Name.Contains(filter.Name!))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Status), a => a.Status == filter.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a => a.Name.Contains(query.Keyword!));
        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderBy(a => a.Id).Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);
        return PageResult.Build(rows.Select(SysAiMcpServerMapper.ToVo).ToList(), total);
    }
}

public sealed class GetSysAiMcpServerQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiMcpServerQuery, SysAiMcpServerVo?>
{
    public async ValueTask<SysAiMcpServerVo?> Handle(GetSysAiMcpServerQuery query,
        CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysAiMcpServer>().Where(a => a.Id == query.Id)
            .FirstAsync(cancellationToken);
        return entity is null ? null : SysAiMcpServerMapper.ToVo(entity);
    }
}

public sealed class ProbeSysAiMcpServerQueryHandler(IMcpServerProbe probe)
    : IQueryHandler<ProbeSysAiMcpServerQuery, SysAiMcpServerProbeVo>
{
    public ValueTask<SysAiMcpServerProbeVo> Handle(ProbeSysAiMcpServerQuery query,
        CancellationToken cancellationToken)
        => probe.ProbeAsync(query.Body, cancellationToken);
}

/// <summary>供 AI 运行时读取的启用服务目录；仅在此内部边界还原 Header 值。</summary>
public sealed class AiMcpServerDirectory(ISysAiMcpServerRepository repository) : IAiMcpServerDirectory
{
    public async Task<IReadOnlyList<AiMcpServerConnection>> ListEnabledAsync(CancellationToken ct = default)
    {
        var rows = await repository.ListEnabledAsync(ct);
        return rows.Select(row => new AiMcpServerConnection(
            row.Id,
            row.Name,
            row.Endpoint,
            SysAiMcpServer.ParseHeaders(row.HeadersJson),
            row.Version ?? 1,
            row.TransportType,
            row.Command,
            SysAiMcpServer.ParseArguments(row.ArgumentsJson),
            SysAiMcpServer.ParseEnvironment(row.EnvironmentJson),
            SysAiMcpServer.ParseEnabledTools(row.EnabledToolsJson))).ToArray();
    }
}

internal static class SysAiMcpServerMapper
{
    public static SysAiMcpServerVo ToVo(SysAiMcpServer entity) => new()
    {
        Id = entity.Id,
        Name = entity.Name,
        Endpoint = entity.Endpoint,
        TransportType = entity.TransportType,
        Command = entity.Command,
        Arguments = SysAiMcpServer.ParseArguments(entity.ArgumentsJson),
        EnvironmentNames = SysAiMcpServer.ParseEnvironmentNames(entity.EnvironmentJson),
        Description = entity.Description,
        Status = entity.Status,
        HeaderNames = SysAiMcpServer.ParseHeaderNames(entity.HeadersJson),
        EnabledTools = SysAiMcpServer.ParseEnabledTools(entity.EnabledToolsJson),
        Version = entity.Version,
        CreateTime = entity.CreateTime,
        UpdateTime = entity.UpdateTime
    };
}
