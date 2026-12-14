namespace MudAdmin.Modules.OrgSync.Options;

/// <summary>
/// 组织同步选项（OrgSync 配置节）。
/// ChunkSize 为每批用户写入的批大小；DryRunDefault 控制「手动触发是否默认演练」。
/// </summary>
public sealed class OrgSyncOptions
{
    public const string SectionName = "OrgSync";

    /// <summary>每批用户写入的批大小（方案默认 20，范围 1~200）</summary>
    public int ChunkSize { get; set; } = 20;

    /// <summary>手动触发是否默认演练（true 时不写业务表）</summary>
    public bool DryRunDefault { get; set; } = true;

    /// <summary>是否允许删除本地用户（方案硬约束默认 false）</summary>
    public bool AllowUserDelete { get; set; }

    /// <summary>连续未见次数达到该值才允许停用孤儿部门（防分页漏页误停用）</summary>
    public int OrphanGraceRuns { get; set; } = 2;

    /// <summary>单次运行命令超时</summary>
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 企业登录回调地址（管理端 /social-callback 的完整 URL，如 https://admin.example.com/social-callback）。
    /// 与同步源共用同一配置：三方应用后台登记的回调域名必须与此一致，缺失时扫码登录直接拒绝。
    /// </summary>
    public string? SsoCallbackUrl { get; set; }

    /// <summary>批大小越界收敛（调用方显式校验）</summary>
    public int NormalizedChunkSize => Math.Clamp(ChunkSize, 1, 200);
}
