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

/// <summary>远程数据源选项 Handler：只转发 sourceKey 与查询参数，地址与凭据留在服务端配置</summary>
public sealed class GetRemoteFormOptionsQueryHandler(
    IEnumerable<IRemoteOptionSource> sources,
    IFreeSql fsql,
    IWorkflowStartAuthorizer startAuthorizer,
    ICurrentUser currentUser)
    : IQueryHandler<GetRemoteFormOptionsQuery, IReadOnlyList<RemoteOptionItem>>
{
    public async ValueTask<IReadOnlyList<RemoteOptionItem>> Handle(GetRemoteFormOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var allowed = await WorkflowRemoteOptionScope.GetAllowedSourceKeysAsync(fsql, startAuthorizer,
            currentUser, cancellationToken);
        if (allowed is not null && !allowed.Contains(query.SourceKey))
        {
            throw new DomainException("无权读取该表单数据源");
        }
        var source = sources.FirstOrDefault(item => item.IsRegistered(query.SourceKey))
                     ?? throw new DomainException($"表单数据源[{query.SourceKey}]未登记");
        return await source.FetchAsync(query.SourceKey, query.Parameters, cancellationToken);
    }
}
