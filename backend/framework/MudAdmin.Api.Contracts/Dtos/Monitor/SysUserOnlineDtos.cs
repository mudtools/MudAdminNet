namespace MudAdmin.Api.Contracts.Dtos.Monitor;

/// <summary>
/// 在线用户：由会话快照（LoginUser）投影而来，tokenId 为会话键中的令牌。
/// loginTime 为毫秒时间戳（与源 LoginUser.loginTime 一致，前端按时间戳渲染）。
/// </summary>
public class SysUserOnlineVo
{
    /// <summary>会话标识（令牌）</summary>
    public string? TokenId { get; set; }

    /// <summary>
    /// 设备实例标识（登录时由客户端上报，会话快照原样回放）。
    /// 移动端会话控制器 <c>frontend/app/src/session/controller.ts</c> 的 <c>ensureDeviceId</c> 即该值；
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
