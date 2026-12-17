namespace MudAdmin.SharedKernel.Constants;

/// <summary>缓存键常量（与源端 CacheConstants + Redis 命名对齐；双跑期 key 前缀隔离）</summary>
public static class CacheConstants
{
    /// <summary>验证码 redis key（源端 captcha_codes:%s）</summary>
    public const string CaptchaCodeKey = "captcha_codes:";

    /// <summary>登录用户 redis key（sa-token TokenSession；key = Authorization:login:token:%s）</summary>
    public const string LoginTokenKey = "login:token:";

    /// <summary>登录账户 redis key（登录失败次数，锁定语义）</summary>
    public const string PwdErrCntKey = "pwd_err_cnt:";

    /// <summary>密码错误锁定 redis key（达到最大错误次数后写入，TTL = 锁定时长）</summary>
    public const string PwdErrLockKey = "pwd_err_lock:";

    /// <summary>登录欢迎票据前缀（key = login:welcome:{clientId}:{userId}；登录/入口兑换写入、SSE 建连 GETDEL 消费，一次性）</summary>
    public const string WelcomeTicketKey = "login:welcome:";

    /// <summary>构造欢迎票据键：按客户端隔离，同用户多端在线时互不抢占彼此的欢迎消息</summary>
    public static string WelcomeTicket(string clientId, long userId) => $"{WelcomeTicketKey}{clientId}:{userId}";

    /// <summary>入口一次性票据 key 前缀。</summary>
    public const string EntryTicketKey = "auth:entry:ticket:";

    /// <summary>防重提交 redis key</summary>
    public const string RepeatSubmitKey = "repeat_submit:";

    /// <summary>限流 redis key</summary>
    public const string RateLimitKey = "rate_limit:";

    /// <summary>第三方授权 state redis key</summary>
    public const string SocialStateKey = "social_state:";

    /// <summary>系统配置缓存</summary>
    public const string SysConfigKey = "sys_config:";

    /// <summary>字典数据缓存（key = sys_dict:{dictType}）</summary>
    public const string SysDictKey = "sys_dict:";

    /// <summary>字典全局版本号（变更计数，用于在线端轻量校验）</summary>
    public const string SysDictVersionKey = "sys_dict:version";

    /// <summary>字典变更广播主题（dict:changed，负载为 DictChangedEvent 的 camelCase JSON）</summary>
    public const string SysDictChangedTopic = "dict:changed";

    /// <summary>字典类型缓存（key = sys_dict_type:{dictType}）</summary>
    public const string SysDictTypeKey = "sys_dict_type:";

    /// <summary>OSS 配置缓存</summary>
    public const string SysOssKey = "sys_oss:";

    /// <summary>客户端策略缓存（sys_client 运行期校验：access_path/ip_whitelist/status）</summary>
    public const string SysClientKey = "sys_client:";

    /// <summary>部门子树缓存全局版本号（部门写命令成功后递增，版本变更即整体失效）</summary>
    public const string DeptScopeVersionKey = "datascope:dept:ver";

    /// <summary>AI 会话快照缓存键前缀（key = ai:session:{userId}:{sessionId}，按用户分区防跨用户读写）</summary>
    public const string AiSessionKeyPrefix = "ai:session:";

    /// <summary>AI 技能运行时目录缓存键前缀（key = ai:skill:catalog:*；写操作按模式失效）</summary>
    public const string AiSkillCatalogKey = "ai:skill:catalog:";

    /// <summary>字段翻译缓存键前缀（key = trans:{typeKey}:{id}，正/负缓存均由 TTL 过期）</summary>
    public const string TranslationKeyPrefix = "trans:";

    /// <summary>拼装单条翻译缓存键（写命令精确失效与读取必须共用同一格式）</summary>
    public static string TranslationKey(string typeKey, long id)
        => TranslationKeyPrefix + typeKey + ":" + id;

    /// <summary>缓存有效期（默认，分钟）</summary>
    public const int DefaultExpires = 30;

    /// <summary>登录会话有效期（分钟）</summary>
    public const int LoginSessionExpires = 24 * 60 * 30;
}