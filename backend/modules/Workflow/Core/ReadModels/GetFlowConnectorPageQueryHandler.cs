using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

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
