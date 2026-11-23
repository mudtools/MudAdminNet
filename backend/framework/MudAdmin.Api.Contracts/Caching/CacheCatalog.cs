using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Api.Contracts.Caching;

/// <summary>缓存名称描述（对应源 CacheConstants/CacheNames：名称 + 说明 + 键前缀；SuperAdminOnly 项仅超管可见可操作）</summary>
public sealed record CacheNameDescriptor(string CacheName, string Remark, string KeyPattern, bool SuperAdminOnly = false);

/// <summary>
/// 缓存目录（对应源 <c>CacheConstants</c> 的枚举清单 + <c>CacheUtils</c> 的 name→前缀约定）：
/// 监控端点只允许枚举/清理目录内的键，避免通过接口误删任意 key（如会话令牌）。
/// </summary>
public static class CacheCatalog
{
    /// <summary>会话缓存名（键名即 JWT、值含 RefreshToken，整体仅超管可见）</summary>
    public const string LoginTokens = "login_tokens";

    /// <summary>用户名下全部缓存（顺序与源端菜单一致）</summary>
    public static IReadOnlyList<CacheNameDescriptor> All { get; } =
    [
        new(LoginTokens, "用户信息", TokenConstants.LoginTokenPrefix + "*", SuperAdminOnly: true),
        new("sys_config", "配置信息", CacheConstants.SysConfigKey + "*"),
        new("sys_dict", "数据字典", CacheConstants.SysDictKey + "*"),
        new("captcha_codes", "验证码", CacheConstants.CaptchaCodeKey + "*"),
        new("repeat_submit", "防重提交", CacheConstants.RepeatSubmitKey + "*"),
        new("rate_limit", "限流", CacheConstants.RateLimitKey + "*"),
        new("pwd_err_cnt", "密码错误次数", CacheConstants.PwdErrCntKey + "*"),
        new("trans", "翻译缓存", CacheConstants.TranslationKeyPrefix + "*"),
        new("ai_session", "AI 会话", CacheConstants.AiSessionKeyPrefix + "*"),
    ];

    /// <summary>按名称查描述（大小写不敏感）</summary>
    public static CacheNameDescriptor? Find(string? cacheName)
        => All.FirstOrDefault(item =>
            string.Equals(item.CacheName, cacheName?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>键是否属于目录内任一缓存（清理单键时的白名单校验）</summary>
    public static bool IsManagedKey(string key)
        => All.Any(item => key.StartsWith(item.KeyPattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase));

    /// <summary>超管门控：SuperAdminOnly 缓存对非超管整体不可见（601，不泄露存在性）</summary>
    public static void EnsureAccessible(CacheNameDescriptor descriptor, ICurrentUser currentUser)
    {
        if (descriptor.SuperAdminOnly && currentUser.LoginUser?.IsSuperAdmin != true)
        {
            throw new DomainException("没有访问权限");
        }
    }

    /// <summary>超管门控（单键路径）：键命中 SuperAdminOnly 前缀时同样校验</summary>
    public static void EnsureKeyAccessible(string key, ICurrentUser currentUser)
    {
        var descriptor = All.FirstOrDefault(item =>
            item.SuperAdminOnly && key.StartsWith(item.KeyPattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase));
        if (descriptor is not null)
        {
            EnsureAccessible(descriptor, currentUser);
        }
    }
}
