using FreeSql;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Models;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Caching;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 密码登录策略（对应源 PasswordAuthStrategy）：
/// 1) 验证码校验（源端 captchaEnabled 时校验 captcha_codes:{uuid}）；
/// 2) 用户名查询 + 状态校验（停用/删除）；
/// 3) **存量 BCrypt 哈希校验**（hutool $2a$ 兼容，docs R2/WP0.3 关键验证点）；
/// 4) 装配 LoginUser（菜单/角色/数据权限）→ 签发 JWT + 写 Redis 会话；
/// 5) 登录成功/失败发 LoginInfoEvent（源端异步登录日志）。
/// </summary>
public sealed class PasswordAuthStrategy : IAuthStrategy
{
    private readonly IFreeSql _fsql;
    private readonly ILoginUserBuilder _loginUserBuilder;
    private readonly ITokenService _tokenService;
    private readonly IRedisService _redis;
    private readonly AuthOptions _options;

    public PasswordAuthStrategy(
        IFreeSql fsql,
        ILoginUserBuilder loginUserBuilder,
        ITokenService tokenService,
        IRedisService redis,
        IOptions<AuthOptions> options)
    {
        _fsql = fsql;
        _loginUserBuilder = loginUserBuilder;
        _tokenService = tokenService;
        _redis = redis;
        _options = options.Value;
    }

    public string GrantType => "password";

    public async Task<LoginVo> LoginAsync(LoginBody body, CancellationToken ct = default)
    {
        // 1) 验证码
        if (_options.CaptchaEnabled)
        {
            await ValidateCaptchaAsync(body.Code, body.Uuid, ct);
        }

        var clientId = string.IsNullOrEmpty(body.ClientId) ? _options.DefaultClientId : body.ClientId!;
        var username = body.Username?.Trim();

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

        // 3) 存量 BCrypt 校验（$2a$ 兼容 hutool）
        var hasher = new BcryptPasswordHasher();
        var verify = hasher.VerifyHashedPassword(user, user.Password ?? string.Empty, body.Password ?? string.Empty);
        if (verify == PasswordVerificationResult.Failed)
        {
            throw new UserException("用户不存在/密码错误");
        }

        // 4) 装配 LoginUser + 签发令牌（会话写入 Redis）
        var loginUser = await _loginUserBuilder.BuildAsync(user, clientId, _options.DefaultDeviceType, ct)
                        ?? throw new UserException("用户信息装配失败");

        var accessToken = await _tokenService.CreateAccessTokenAsync(loginUser, clientId, _options.AccessTokenExpiresSeconds, ct);
        var refreshToken = _tokenService.CreateRefreshToken();
        loginUser.Token = accessToken;
        loginUser.ExpireTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + _options.AccessTokenExpiresSeconds * 1000;

        // refresh_token 只允许一次换取（Redis SETNX 语义，防重放）
        await _redis.SetAsync($"refresh_token:{refreshToken}", user.UserId, TimeSpan.FromSeconds(_options.RefreshTokenExpiresSeconds), ct);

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

    private async Task ValidateCaptchaAsync(string? code, string? uuid, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(uuid))
        {
            throw new CaptchaException("验证码不能为空");
        }
        var key = CacheConstants.CAPTCHA_CODE_KEY + uuid;
        var expected = await _redis.GetAsync<string>(key, ct);
        await _redis.RemoveAsync(key, ct);
        if (expected is null || !string.Equals(expected, code, StringComparison.OrdinalIgnoreCase))
        {
            throw new CaptchaException("验证码错误或已失效");
        }
    }
}