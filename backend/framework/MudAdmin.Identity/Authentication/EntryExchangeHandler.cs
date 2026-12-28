using Mediator;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Dtos.Auth;
using MudAdmin.Application.Auth;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.Application.Auth.Ports;
namespace MudAdmin.Identity;

/// <summary>
/// 入口票据兑换 Handler：GETDEL 原子消费，重复/过期票据统一拒绝。
/// 放在 Identity 是因为签发目标端令牌必须复用 <see cref="LoginTokenIssuer"/> 的会话与超时语义。
/// 兑换成功补写目标端登录日志（复用 <see cref="LoginEventPublisher"/>），失败不记日志。
/// </summary>
public sealed class ExchangeEntryTicketCommandHandler(
    IClientPolicyReader clientPolicyReader,
    IEntryAccessReader entryAccessReader,
    IUserSessionManager sessionManager,
    LoginTokenIssuer tokenIssuer,
    ICacheStore cache,
    IClientInfo clientInfo,
    IMediator mediator,
    TimeProvider timeProvider,
    ILogger<ExchangeEntryTicketCommandHandler> logger)
    : ICommandHandler<ExchangeEntryTicketCommand, LoginVo>
{
    private const string Purpose = "entry";

    public async ValueTask<LoginVo> Handle(ExchangeEntryTicketCommand command, CancellationToken cancellationToken)
    {
        var ticket = command.Body.Ticket?.Trim();
        if (string.IsNullOrEmpty(ticket))
        {
            throw new ServiceException(ErrorCodes.EntryForbidden, "入口票据无效或已过期");
        }

        var payload = await cache.TakeAsync<EntryTicketPayload>(CacheConstants.EntryTicketKey + ticket,
            cancellationToken);
        if (payload is null || payload.Purpose != Purpose)
        {
            throw new ServiceException(ErrorCodes.EntryForbidden, "入口票据无效或已过期");
        }

        var requestedClientId = command.Body.TargetClientId?.Trim();
        if (!string.IsNullOrEmpty(requestedClientId)
            && !string.Equals(requestedClientId, payload.TargetClientId, StringComparison.Ordinal))
        {
            throw new ServiceException(ErrorCodes.DomainMismatch, "入口票据与目标端不匹配");
        }

        var requestedDeviceId = command.Body.DeviceId?.Trim();
        if (string.IsNullOrEmpty(requestedDeviceId)
            || !string.Equals(requestedDeviceId, payload.DeviceId, StringComparison.Ordinal))
        {
            throw new ServiceException(ErrorCodes.EntryForbidden, "入口票据与设备不匹配");
        }

        var policy = ClientPolicyValidator.RequireEnabled(
            await clientPolicyReader.GetAsync(payload.TargetClientId, cancellationToken), payload.TargetClientId);
        ClientPolicyValidator.Validate(policy, policy.GrantTypes.Count > 0 ? policy.GrantTypes[0] : "password",
            policy.DeviceType, command.Body.ClientVersion, clientInfo.Ip, clientInfo.RequestPath);
        if (!string.Equals(policy.Domain, payload.Domain, StringComparison.Ordinal))
        {
            throw new ServiceException(ErrorCodes.DomainMismatch, "客户端入口已变更，请重新登录");
        }
        var loginUser = await sessionManager.RebuildAsync(payload.UserId, policy.ClientId, cancellationToken)
                        ?? throw new NotLoginException();
        if (!await entryAccessReader.CanEnterAsync(payload.UserId, loginUser.IsSuperAdmin, policy.Domain,
                policy.DeviceType, cancellationToken))
        {
            throw new ServiceException(ErrorCodes.EntryForbidden, "当前账号没有该入口权限");
        }

        var loginVo = await tokenIssuer.IssueCoreAsync(loginUser, policy.ClientId, policy, payload.DeviceId,
            command.Body.ClientVersion, resetDeviceRevocation: false, ct: cancellationToken);
        // 入口兑换同样属于「进入目标端」：补发该端欢迎票据（按 clientId 隔离，不打扰已登录的其他端）
        await tokenIssuer.IssueWelcomeTicketAsync(loginUser.UserId, policy.ClientId, cancellationToken);
        // 目标端已登录但原先无留痕：补写一条成功日志，失败由发布器兜底，不影响已签发令牌
        await LoginEventPublisher.TryPublishAsync(mediator, clientInfo, policy.DeviceType, timeProvider, logger,
            loginUser.Username, policy.ClientId, "0", "入口兑换登录成功");
        return loginVo;
    }
}
