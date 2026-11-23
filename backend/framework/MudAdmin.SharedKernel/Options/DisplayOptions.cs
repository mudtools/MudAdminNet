namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 系统时区配置（唯一事实来源）：服务端生成物（Excel 单元格、导出文件名）与 Cron 表达式解释共用。
/// 服务端无法获知浏览器时区，故显式约定；接口 JSON 一律输出 ISO 8601，由前端按浏览器时区渲染。
/// </summary>
public sealed class DisplayOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Display";

    /// <summary>系统时区 IANA 标识（默认 Asia/Shanghai）</summary>
    public string TimeZone { get; set; } = "Asia/Shanghai";

    /// <summary>解析时区；非法标识回退 UTC，不阻断导出与调度</summary>
    public TimeZoneInfo Resolve()
        => TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;
}
