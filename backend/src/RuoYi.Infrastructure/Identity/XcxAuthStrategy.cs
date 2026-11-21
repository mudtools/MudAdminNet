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
/// 微信小程序认证策略（对应源 XcxAuthStrategy，grantType=xcx）：
/// xcxCode 换 openid（骨架：握手待 P1）→ 按 openid + 平台 xcx 查 sys_social 绑定 →
/// 未绑定报错（源端 loadUserByOpenid 为"自行实现"，此处按 sys_social 打开方式落地）→
/// 加载用户 → 装配 LoginUser（带 openid）→ 签发令牌（LoginVo.openid 回传）。
/// </summary>
public sealed partial class XcxAuthStrategy(
    ISocialAuthProvider socialProvider,
    IFreeSql fsql,
    ILoginUserBuilder loginUserBuilder,
    LoginTokenIssuer tokenIssuer,
    IMediator mediator,
    IClientInfo clientInfo,
    IOptions<AuthOptions> options,
    ILogger<XcxAuthStrategy> logger,
    TimeProvider timeProvider) : IAuthStrategy
{
    public string GrantType => "xcx";

    public async Task<LoginVo> LoginAsync(LoginBody body, CancellationToken ct = default)
    {
        var clientId = string.IsNullOrEmpty(body.ClientId) ? options.Value.DefaultClientId : body.ClientId!;
        var appid = body.Appid?.Trim();
        var xcxCode = body.XcxCode?.Trim();

        try
        {
            var (loginVo, userName) = await AuthenticateAsync(clientId, appid, xcxCode, ct);
            // 成功日志用户名取装配结果（入参 appid 是小程序标识，不是账号）
            await TryPublishLoginEventAsync(userName, clientId, "0", "登录成功");
            return loginVo;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 失败时账号尚不可知：保留提交标识，Msg 携带平台名
            await TryPublishLoginEventAsync(appid, clientId, "1", $"[xcx] {ex.Message}");
            throw;
        }
    }

    private async Task<(LoginVo Vo, string? UserName)> AuthenticateAsync(string clientId, string? appid, string? xcxCode, CancellationToken ct)
    {
        // 1) 参数校验（源 @NotBlank）
        if (string.IsNullOrWhiteSpace(xcxCode))
        {
            throw new ServiceException("小程序登录凭证不能为空");
        }
        if (string.IsNullOrWhiteSpace(appid))
        {
            throw new ServiceException("小程序 appid 不能为空（多小程序场景识别）");
        }

        // 2) 登录凭证校验：xcxCode → openid（+ 可能 unionId）；骨架阶段握手待 P1
        var authUser = await socialProvider.AuthenticateWechatMiniProgramAsync(appid, xcxCode, ct);
        var openid = authUser.OpenId ?? authUser.Uuid;
        if (string.IsNullOrEmpty(openid))
        {
            throw new ServiceException("小程序登录失败：未获取到 openid");
        }

        // 3) 按 openid + 平台（xcx）查绑定用户（源 loadUserByOpenid 的落地实现）
        var social = await fsql.Select<SysSocial>()
            .Where(a => a.OpenId == openid && a.Source == "xcx")
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);
        if (social is null)
        {
            throw new ServiceException("该小程序账号未绑定系统用户，请先完成系统用户绑定");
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

        // 5) 装配 LoginUser（openid 随会话快照保存）+ 签发令牌（openid 回传前端）
        var loginUser = await loginUserBuilder.BuildAsync(user, clientId, options.Value.DefaultDeviceType, ct)
                        ?? throw new UserException("用户信息装配失败");
        await LoginRecordWriter.RecordAsync(fsql, user, clientInfo.Ip, logger, ct);
        loginUser.OpenId = openid;

        var loginVo = await tokenIssuer.IssueAsync(loginUser, clientId, ct);
        loginVo.Openid = openid;
        return (loginVo, loginUser.Username);
    }

    /// <summary>发布登录日志事件：日志失败不得影响登录结果</summary>
    private async Task TryPublishLoginEventAsync(string? appid, string clientId, string status, string message)
    {
        try
        {
            await mediator.Publish(new LoginInfoEvent(
                appid,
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
            Log.LogWarning1(logger, ex, appid, status);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "登录日志写入失败（不影响登录结果）：appid={Appid} status={Status}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string appid, string status);

    }
}