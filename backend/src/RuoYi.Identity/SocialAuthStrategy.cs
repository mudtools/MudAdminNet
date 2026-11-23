using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Events;
using RuoYi.Api.Contracts.Models;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 第三方授权登录策略（对应源 SocialAuthStrategy，grantType=social）：
/// OAuth 握手（骨架：state/平台校验已落地，握手待 P1）→ 按 authId=source+uuid 查 sys_social 绑定 →
/// 未绑定禁止登录（源"绑定后才可以登录"）→ 加载用户（存在/停用校验）→ 装配 LoginUser → 签发令牌。
/// 登录成功后的欢迎消息推送（源 AuthController 5 秒延迟）暂不随策略落地，由前端消息中心统一处理。
/// </summary>
public sealed partial class SocialAuthStrategy(
    ISocialAuthProvider socialProvider,
    IFreeSql fsql,
    ILoginUserBuilder loginUserBuilder,
    LoginTokenIssuer tokenIssuer,
    IMediator mediator,
    IClientInfo clientInfo,
    IOptions<AuthOptions> options,
    ILogger<SocialAuthStrategy> logger,
    TimeProvider timeProvider) : IAuthStrategy
{
    public string GrantType => "social";

    public async Task<LoginVo> LoginAsync(LoginBody body, CancellationToken ct = default)
    {
        var clientId = string.IsNullOrEmpty(body.ClientId) ? options.Value.DefaultClientId : body.ClientId!;
        var source = body.Source?.Trim();
        var socialCode = body.SocialCode?.Trim();
        var socialState = body.SocialState?.Trim();

        try
        {
            var (loginVo, userName) = await AuthenticateAsync(clientId, source, socialCode, socialState, ct);
            // 成功日志用户名取装配结果（入参 source 是平台名，不是账号）
            await TryPublishLoginEventAsync(userName, clientId, "0", "登录成功");
            return loginVo;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 失败时账号尚不可知：保留提交标识，Msg 携带平台名
            await TryPublishLoginEventAsync(source, clientId, "1", $"[{source}] {ex.Message}");
            throw;
        }
    }

    private async Task<(LoginVo Vo, string? UserName)> AuthenticateAsync(string clientId, string? source, string? socialCode,
        string? socialState, CancellationToken ct)
    {
        // 1) 参数校验（源 @NotBlank + ValidatorUtils）
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(socialCode) || string.IsNullOrWhiteSpace(socialState))
        {
            throw new ServiceException("第三方登录参数缺失");
        }

        // 2) OAuth 握手（state 一次性校验在提供方内完成；骨架阶段未配置平台直接报错）
        var authUser = await socialProvider.AuthenticateAsync(source, socialCode, socialState, ct);

        // 3) 按 authId 查绑定（源 selectByAuthId：未绑定不允许登录）
        var authId = source + authUser.Uuid;
        var social = await fsql.Select<SysSocial>().Where(a => a.AuthId == authId).FirstAsync(ct);
        if (social is null)
        {
            throw new ServiceException("你还没有绑定第三方账号，绑定后才可以登录！");
        }

        // 4) 加载用户 + 状态校验
        var user = await fsql.Select<SysUser>().Where(a => a.UserId == social.UserId).FirstAsync(ct);
        if (user is null)
        {
            throw new UserException("登录用户不存在");
        }
        if (user.Status == SystemConstants.Disable)
        {
            throw new UserException("对不起，您的账号已停用");
        }

        // 5) 装配 LoginUser + 签发令牌
        var loginUser = await loginUserBuilder.BuildAsync(user, clientId, options.Value.DefaultDeviceType, ct)
                        ?? throw new UserException("用户信息装配失败");
        await LoginRecordWriter.RecordAsync(fsql, user, clientInfo.Ip, logger, ct);
        return (await tokenIssuer.IssueAsync(loginUser, clientId, ct), loginUser.Username);
    }

    /// <summary>发布登录日志事件：日志失败不得影响登录结果</summary>
    private async Task TryPublishLoginEventAsync(string? source, string clientId, string status, string message)
    {
        try
        {
            await mediator.Publish(new LoginInfoEvent(
                source,
                clientId,
                options.Value.DefaultDeviceType,
                clientInfo.Ip,
                null,
                clientInfo.Browser,
                clientInfo.Os,
                status,
                message,
                timeProvider.GetUtcNow().UtcDateTime), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogWarning1(logger, ex, source, status);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "登录日志写入失败（不影响登录结果）：source={Source} status={Status}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string source, string status);

    }
}