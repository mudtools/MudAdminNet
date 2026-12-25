using System.Security.Cryptography;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Dtos.Auth;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Api.Contracts.Commands;

namespace MudAdmin.Application.Auth;

/// <summary>入口公开配置（匿名）：返回客户端展示与登录策略，不返回 secret。</summary>
public sealed record GetEntryConfigQuery(string? ClientId) : IQuery<EntryConfigVo>;

/// <summary>签发入口票据（登录）：60 秒一次性，绑定用户、目标客户端、域与设备。</summary>
public sealed record IssueEntryTicketCommand(EntryTicketBody Body) : ICommand<EntryTicketVo>, INonTransactionalCommand;

/// <summary>兑换入口票据（匿名）：原子消费后重建会话并签发目标端令牌。</summary>
public sealed record ExchangeEntryTicketCommand(EntryExchangeBody Body) : ICommand<LoginVo>, INonTransactionalCommand;

/// <summary>入口票据签发 Handler。</summary>
public sealed class IssueEntryTicketCommandHandler(
    ICurrentUser currentUser,
    IClientPolicyReader clientPolicyReader,
    IEntryAccessReader entryAccessReader,
    ICacheStore cache)
    : ICommandHandler<IssueEntryTicketCommand, EntryTicketVo>
{
    private const int TicketTtlSeconds = 60;
    private const string Purpose = "entry";

    public async ValueTask<EntryTicketVo> Handle(IssueEntryTicketCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }
        var clientId = command.Body.TargetClientId?.Trim();
        if (string.IsNullOrEmpty(clientId))
        {
            throw new ServiceException("目标客户端标识不能为空");
        }

        var policy = ClientPolicyValidator.RequireEnabled(
            await clientPolicyReader.GetAsync(clientId, cancellationToken), clientId);
        ClientPolicyValidator.Validate(policy, policy.GrantTypes.Count > 0 ? policy.GrantTypes[0] : "password",
            policy.DeviceType, command.Body.ClientVersion);
        if (!await entryAccessReader.CanEnterAsync(userId, currentUser.IsAdmin, policy.Domain, policy.DeviceType,
                cancellationToken))
        {
            throw new ServiceException(ErrorCodes.EntryForbidden, "当前账号没有该入口权限");
        }

        var deviceId = NormalizeDeviceId(command.Body.DeviceId, policy.DeviceType);
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var payload = new EntryTicketPayload(userId, policy.ClientId, policy.Domain, deviceId, Purpose);
        var stored = await cache.SetIfNotExistsAsync(CacheConstants.EntryTicketKey + ticket, payload,
            TimeSpan.FromSeconds(TicketTtlSeconds), cancellationToken);
        if (!stored)
        {
            throw new ServiceException("入口票据签发失败，请重试");
        }

        return new EntryTicketVo
        {
            Ticket = ticket,
            TargetClientId = policy.ClientId,
            DeviceId = deviceId,
            ExpiresIn = TicketTtlSeconds
        };
    }

    internal static string NormalizeDeviceId(string? deviceId, string deviceType)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return $"{(deviceType == "app" ? "app" : "web")}-{Guid.NewGuid():N}";
        }

        var value = deviceId.Trim();
        if (value.Length > 128 || value.Any(character => !char.IsAsciiLetterOrDigit(character)
                                                         && character is not ('-' or '_' or '.' or ':')))
        {
            throw new ServiceException("设备标识格式无效");
        }
        return value;
    }
}

/// <summary>入口票据载荷（Redis 一次性值）。</summary>
public sealed record EntryTicketPayload(
    long UserId,
    string TargetClientId,
    string Domain,
    string DeviceId,
    string Purpose);
