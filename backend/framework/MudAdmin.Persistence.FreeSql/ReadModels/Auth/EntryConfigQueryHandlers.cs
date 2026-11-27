using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Dtos.Auth;
using MudAdmin.Application.Auth;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Auth;

/// <summary>
/// 入口公开配置 Handler（匿名）：按 clientId 返回展示与登录策略，不返回 secret。
/// 查询实现归读侧，避免应用层出现 IQueryHandler。
/// </summary>
public sealed class GetEntryConfigQueryHandler(
    IClientPolicyReader clientPolicyReader,
    IOptions<AuthOptions> options,
    IClientInfo clientInfo)
    : IQueryHandler<GetEntryConfigQuery, EntryConfigVo>
{
    public async ValueTask<EntryConfigVo> Handle(GetEntryConfigQuery query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.ClientId))
        {
            throw new ServiceException("客户端标识不能为空");
        }

        var policy = await clientPolicyReader.GetAsync(query.ClientId.Trim(), cancellationToken);
        if (policy is null)
        {
            return new EntryConfigVo { ClientId = query.ClientId.Trim(), Enabled = false };
        }

        if (policy.Enabled)
        {
            ClientPolicyValidator.ValidateRequest(policy, clientInfo.Ip, clientInfo.RequestPath);
        }

        return new EntryConfigVo
        {
            ClientId = policy.ClientId,
            Name = policy.Name,
            Domain = policy.Domain,
            DeviceType = policy.DeviceType,
            GrantTypes = policy.GrantTypes.ToList(),
            CaptchaEnabled = options.Value.CaptchaEnabled,
            MinClientVersion = policy.MinClientVersion,
            ActiveTimeout = policy.ActiveTimeout,
            Timeout = policy.Timeout,
            Enabled = policy.Enabled
        };
    }
}
