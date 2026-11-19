using RuoYi.SharedKernel.Constants;

namespace RuoYi.Api.Contracts.Caching;

/// <summary>缓存名称描述（对应源 CacheConstants/CacheNames：名称 + 说明 + 键前缀）</summary>
public sealed record CacheNameDescriptor(string CacheName, string Remark, string KeyPattern);

/// <summary>
/// 缓存目录（对应源 <c>CacheConstants</c> 的枚举清单 + <c>CacheUtils</c> 的 name→前缀约定）：
/// 监控端点只允许枚举/清理目录内的键，避免通过接口误删任意 key（如会话令牌）。
/// </summary>
public static class CacheCatalog
{
    /// <summary>用户名下全部缓存（顺序与源端菜单一致）</summary>
    public static IReadOnlyList<CacheNameDescriptor> All { get; } =
    [
        new("login_tokens", "用户信息", TokenConstants.LOGIN_TOKEN_PREFIX + "*"),
        new("sys_config", "配置信息", CacheConstants.SYS_CONFIG_KEY + "*"),
        new("sys_dict", "数据字典", CacheConstants.SYS_DICT_KEY + "*"),
        new("captcha_codes", "验证码", CacheConstants.CaptchaCodeKey + "*"),
        new("repeat_submit", "防重提交", CacheConstants.REPEAT_SUBMIT_KEY + "*"),
        new("rate_limit", "限流", CacheConstants.RATE_LIMIT_KEY + "*"),
        new("pwd_err_cnt", "密码错误次数", CacheConstants.PWD_ERR_CNT_KEY + "*"),
    ];

    /// <summary>按名称查描述（大小写不敏感）</summary>
    public static CacheNameDescriptor? Find(string? cacheName)
        => All.FirstOrDefault(item =>
            string.Equals(item.CacheName, cacheName?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>键是否属于目录内任一缓存（清理单键时的白名单校验）</summary>
    public static bool IsManagedKey(string key)
        => All.Any(item => key.StartsWith(item.KeyPattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase));
}
