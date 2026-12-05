using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Api.Contracts.Dtos.Monitor;

/// <summary>当前设备推送令牌登记；deviceId 必须与登录会话一致。</summary>
public sealed class DevicePushRegistrationBo
{
    public string DeviceId { get; set; } = string.Empty;

    [Sensitive(SensitiveStrategy.MaskHighSecurity)]
    public string PushToken { get; set; } = string.Empty;

    public string Platform { get; set; } = string.Empty;
    public string? DeviceName { get; set; }
    public string? OsName { get; set; }
    public string? OsVersion { get; set; }
    public string? AppVersion { get; set; }
}

/// <summary>
/// 在线用户（对应源 SysUserOnline）：由会话快照（LoginUser）投影而来，tokenId 为会话键中的令牌。
/// loginTime 为毫秒时间戳（与源 LoginUser.loginTime 一致，前端按时间戳渲染）。
/// </summary>
public class SysUserOnlineVo
{
    /// <summary>会话标识（令牌）</summary>
    public string? TokenId { get; set; }

    /// <summary>
    /// 设备实例标识（登录时由客户端上报，会话快照原样回放）。
    /// 移动端会话控制器 <c>frontend/app/src/session/controller.ts</c> 的 <c>ensureDeviceId()</c> 即该值；
    /// 旧会话未上报时为空，此时只能按令牌识别。
    /// </summary>
    public string? DeviceId { get; set; }

    /// <summary>
    /// 是否当前请求所在会话。
    /// 判定口径（与前端一致）：<b>同一 userId 且（同一 deviceId，或 deviceId 缺失时同一 tokenId）</b>。
    /// 必须按 deviceId 优先：同一设备重复登录会留下多条令牌会话，列表按设备聚合后只保留最近一条，
    /// 保留行的 tokenId 往往不是当前令牌，只比 tokenId 会让"当前设备"永远匹配不上。
    /// </summary>
    public bool IsCurrent { get; set; }

    /// <summary>部门名</summary>
    public string? DeptName { get; set; }

    /// <summary>登录账号</summary>
    public string? UserName { get; set; }

    /// <summary>客户端</summary>
    public string? ClientKey { get; set; }

    /// <summary>设备类型</summary>
    public string? DeviceType { get; set; }

    /// <summary>登录IP</summary>
    public string? Ipaddr { get; set; }

    /// <summary>登录地点</summary>
    public string? LoginLocation { get; set; }

    /// <summary>浏览器</summary>
    public string? Browser { get; set; }

    /// <summary>操作系统</summary>
    public string? Os { get; set; }

    /// <summary>登录时间（毫秒时间戳）</summary>
    public long? LoginTime { get; set; }
}

/// <summary>缓存监控信息（对应源 CacheListInfoVo：info / dbSize / commandStats）</summary>
public class CacheListInfoVo
{
    /// <summary>Redis INFO（扁平化键值）</summary>
    public IReadOnlyDictionary<string, string> Info { get; set; } = new Dictionary<string, string>();

    /// <summary>当前库键总数</summary>
    public long DbSize { get; set; }

    /// <summary>命令统计（name / value）</summary>
    public IReadOnlyList<CacheCommandStatVo> CommandStats { get; set; } = [];
}

/// <summary>缓存名称项（对应源 CacheNameVo：cacheName/remark）</summary>
public class CacheNameVo
{
    /// <summary>缓存名称</summary>
    public string? CacheName { get; set; }

    /// <summary>说明</summary>
    public string? Remark { get; set; }
}

/// <summary>缓存键值详情（对应源 CacheInfoVo：cacheName/cacheKey/cacheValue）</summary>
public class CacheInfoVo
{
    /// <summary>缓存名称</summary>
    public string? CacheName { get; set; }

    /// <summary>缓存键</summary>
    public string? CacheKey { get; set; }

    /// <summary>缓存值（字符串直出；集合/哈希按成员逐行）</summary>
    public string? CacheValue { get; set; }
}

/// <summary>命令统计项（对应源 {name, value} 结构）</summary>
public class CacheCommandStatVo
{
    /// <summary>命令名</summary>
    public string? Name { get; set; }

    /// <summary>调用次数</summary>
    public string? Value { get; set; }
}
