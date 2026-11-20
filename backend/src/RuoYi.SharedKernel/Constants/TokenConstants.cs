namespace RuoYi.SharedKernel.Constants;

/// <summary>Token/JWT 常量（与源端 sa-token + jwt 配置对齐）</summary>
public static class TokenConstants
{
    /// <summary>认证头字段名（token-name）</summary>
    public const string AUTHENTICATION = "Authorization";

    /// <summary>客户端ID Header 名（SecurityConfig 拦截器校验一致性）</summary>
    public const string CLIENT_ID = "clientid";

    /// <summary>API 加密 Header 名（encrypt-key，RSA 传 AES 密钥）</summary>
    public const string ENCRYPT_KEY_HEADER = "encrypt-key";

    /// <summary>令牌前缀</summary>
    public const string PREFIX = "Bearer ";

    /// <summary>JWT 秘钥（开发默认值，生产必须由环境变量/密钥服务注入，见 docs §7.3）</summary>
    public const string SECRET = "abcdefghijklmnopqrstuvwxyz";

    /// <summary>JWT 登录用户标识 claim（对应 sa-token loginId）</summary>
    public const string LOGIN_USER_KEY = "login_user_key";

    /// <summary>会话 Redis key 前缀（token-name:login:token:*）</summary>
    public const string LOGIN_TOKEN_PREFIX = "Authorization:" + CacheConstants.LoginTokenKey;

    /// <summary>用户令牌索引 key 前缀（SET：userId → 该用户全部 accessToken，撤销/刷新按此索引）</summary>
    public const string LOGIN_USER_TOKENS_PREFIX = "login_user_tokens:";

    /// <summary>用户 refresh 索引 key 前缀（SET：userId → 该用户全部 refreshToken，TTL 与 refresh 记录同步；
    /// 会话过期后仍能按用户清理孤儿 refresh，改密/停用即时踢下线对离线设备同样闭环）</summary>
    public const string REFRESH_TOKENS_PREFIX = "refresh_tokens:";

    /// <summary>会话撤销广播主题（载荷 { userId, token }；SSE 按令牌关闭匹配连接，跨节点经 Redis 覆盖）</summary>
    public const string SESSION_REVOKED_TOPIC = "session-revoked";

    /// <summary>clientid claim</summary>
    public const string CLIENT_ID_CLAIM = "clientid";

    /// <summary>设备类型 claim</summary>
    public const string DEVICE_CLAIM = "device";

    /// <summary>用户ID claim</summary>
    public const string USER_ID_CLAIM = "userId";

    /// <summary>部门ID claim</summary>
    public const string DEPT_ID_CLAIM = "deptId";

    /// <summary>access_token 有效期（秒，对应源 sa-token timeout，默认 30 天）</summary>
    public const long ACCESS_TOKEN_EXPIRE_SECONDS = 24 * 60 * 60 * 30L;

    /// <summary>refresh_token 有效期（秒，默认 60 天）</summary>
    public const long REFRESH_TOKEN_EXPIRE_SECONDS = 24 * 60 * 60 * 60L;
}