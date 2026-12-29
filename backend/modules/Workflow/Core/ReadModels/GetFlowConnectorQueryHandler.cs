using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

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
