using FreeSql;

using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Events;
using RuoYi.Api.Contracts.Models;
using RuoYi.Api.Contracts.Security;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 密码登录策略（对应源 PasswordAuthStrategy）：
/// 1) 验证码校验（源端 captchaEnabled 时校验 captcha_codes:{uuid}）；
/// 2) 用户名查询 + 状态校验（停用/删除）；
/// 3) **存量 BCrypt 哈希校验**（hutool $2a$ 兼容，docs R2/WP0.3 关键验证点）；
/// 4) 装配 LoginUser（菜单/角色/数据权限）→ 签发 JWT + 写 Redis 会话；
/// 5) 登录成功/失败发布 LoginInfoEvent（源端异步登录日志，由 Notification Handler 落库）。
/// </summary>
public sealed class PasswordAuthStrategy : IAuthStrategy
{
    private readonly IFreeSql _fsql;
    private readonly ILoginUserBuilder _loginUserBuilder;
    private readonly ITokenService _tokenService;
    private readonly ICacheStore _cache;
    private readonly IMediator _mediator;
    private readonly IClientInfo _clientInfo;
    private readonly IPasswordVerifier _passwordVerifier;
    private readonly ILogger<PasswordAuthStrategy> _logger;
    private readonly AuthOptions _options;
    private readonly TimeProvider _timeProvider;

    public PasswordAuthStrategy(
        IFreeSql fsql,
        ILoginUserBuilder loginUserBuilder,
        ITokenService tokenService,
        ICacheStore cache,
        IMediator mediator,
        IClientInfo clientInfo,
        IPasswordVerifier passwordVerifier,
        ILogger<PasswordAuthStrategy> logger,
        IOptions<AuthOptions> options,
        TimeProvider timeProvider)
    {
        _fsql = fsql;
        _loginUserBuilder = loginUserBuilder;
        _tokenService = tokenService;
        _cache = cache;
        _mediator = mediator;
        _clientInfo = clientInfo;
        _passwordVerifier = passwordVerifier;
        _logger = logger;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    public string GrantType => "password";

    public async Task<LoginVo> LoginAsync(LoginBody body, CancellationToken ct = default)
    {
        var clientId = string.IsNullOrEmpty(body.ClientId) ? _options.DefaultClientId : body.ClientId!;
        var username = body.Username?.Trim();

        try
        {
            var loginVo = await AuthenticateAsync(body, clientId, username, ct);
            await TryPublishLoginEventAsync(username, clientId, "0", "登录成功");
            return loginVo;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await TryPublishLoginEventAsync(username, clientId, "1", ex.Message);
            throw;
        }
    }

    private async Task<LoginVo> AuthenticateAsync(LoginBody body, string clientId, string? username, CancellationToken ct)
    {
        // 1) 验证码
        if (_options.CaptchaEnabled)
        {
            await ValidateCaptchaAsync(body.Code, body.Uuid, ct);
        }

        // 2) 用户查询（全局过滤器已排除 del_flag='1'）
        var user = string.IsNullOrEmpty(username)
            ? null
            : await _fsql.Select<SysUser>().Where(a => a.UserName == username).FirstAsync(ct);
        if (user is null)
        {
            throw new UserException("用户不存在/密码错误");
        }
        if (user.Status == SystemConstants.DISABLE)
        {
            throw new UserException("对不起，您的账号已停用");
        }

        // 3) 存量 BCrypt 校验（$2a$ 兼容 hutool）；哈希算法经 IPasswordVerifier 端口隔离
        if (!_passwordVerifier.Verify(user.Password ?? string.Empty, body.Password ?? string.Empty))
        {
            throw new UserException("用户不存在/密码错误");
        }

        // 4) 装配 LoginUser + 签发令牌（会话写入 Redis，CreateAccessTokenAsync 内部 await 写入）
        var loginUser = await _loginUserBuilder.BuildAsync(user, clientId, _options.DefaultDeviceType, ct)
                        ?? throw new UserException("用户信息装配失败");
        await LoginRecordWriter.RecordAsync(_fsql, user, _clientInfo.Ip, _logger, ct);

        var accessToken = await _tokenService.CreateAccessTokenAsync(loginUser, clientId,
            _options.AccessTokenExpiresSeconds, ct);
        var refreshToken = _tokenService.CreateRefreshToken();
        loginUser.Token = accessToken;
        loginUser.RefreshToken = refreshToken;
        loginUser.ExpireTime = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds()
                               + _options.AccessTokenExpiresSeconds * 1000;

        // 会话必须在 Token/RefreshToken/ExpireTime 补齐后写入，否则 Redis 里是空快照，登出无法清理 refresh
        await _tokenService.SaveSessionAsync(accessToken, loginUser,
            TimeSpan.FromSeconds(_options.AccessTokenExpiresSeconds), ct);
        await _tokenService.StoreRefreshTokenAsync(refreshToken,
            new RefreshTokenInfo(user.UserId, accessToken, clientId),
            TimeSpan.FromSeconds(_options.RefreshTokenExpiresSeconds), ct);

        // 5) 返回 LoginVo（snake_case 契约）
        return new LoginVo
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpireIn = _options.AccessTokenExpiresSeconds,
            RefreshExpireIn = _options.RefreshTokenExpiresSeconds,
            ClientId = clientId,
            Scope = string.Join(",", loginUser.MenuPermission)
        };
    }

    /// <summary>发布登录日志事件：日志失败不得影响登录结果，故整体兜底</summary>
    private async Task TryPublishLoginEventAsync(string? userName, string clientId, string status, string message)
    {
        try
        {
            await _mediator.Publish(new LoginInfoEvent(
                userName,
                clientId,
                _options.DefaultDeviceType,
                _clientInfo.Ip,
                null,
                _clientInfo.Browser,
                _clientInfo.Os,
                status,
                message,
                _timeProvider.GetUtcNow().UtcDateTime), CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "登录日志写入失败（不影响登录结果）：user={UserName} status={Status}", userName, status);
        }
    }

    private async Task ValidateCaptchaAsync(string? code, string? uuid, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(uuid))
        {
            throw new CaptchaException("验证码不能为空");
        }
        var key = CacheConstants.CaptchaCodeKey + uuid;
        var expected = await _cache.GetAsync<string>(key, ct);
        await _cache.RemoveAsync(key, ct);
        if (expected is null || !string.Equals(expected, code, StringComparison.OrdinalIgnoreCase))
        {
            throw new CaptchaException("验证码错误或已失效");
        }
    }
}
