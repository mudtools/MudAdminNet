using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>已登记远程数据源 Handler：合并所有适配器的清单并按 sourceKey 去重</summary>
public sealed class GetRemoteFormOptionSourcesQueryHandler(
    IEnumerable<IRemoteOptionSource> sources,
    IFreeSql fsql,
    IWorkflowStartAuthorizer startAuthorizer,
    ICurrentUser currentUser)
    : IQueryHandler<GetRemoteFormOptionSourcesQuery, IReadOnlyList<RemoteOptionSourceInfo>>
{
    public async ValueTask<IReadOnlyList<RemoteOptionSourceInfo>> Handle(GetRemoteFormOptionSourcesQuery query,
        CancellationToken cancellationToken)
    {
        var allowed = await WorkflowRemoteOptionScope.GetAllowedSourceKeysAsync(fsql, startAuthorizer,
            currentUser, cancellationToken);
        var infos = sources.SelectMany(source => source.Sources)
            .GroupBy(info => info.SourceKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(info => info.SourceKey, StringComparer.OrdinalIgnoreCase)
            .AsEnumerable();
        if (allowed is not null)
        {
            infos = infos.Where(info => allowed.Contains(info.SourceKey));
        }
        return infos.ToList();
    }
}
