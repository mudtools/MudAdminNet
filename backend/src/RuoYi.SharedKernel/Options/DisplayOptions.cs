namespace RuoYi.SharedKernel.Options;

/// <summary>
/// 展示时区配置：仅用于服务端生成物（Excel 单元格、导出文件名等）。
/// 服务端无法获知浏览器时区，故显式约定；接口 JSON 一律输出 ISO 8601，由前端按浏览器时区渲染。
/// </summary>
public sealed class DisplayOptions
{
    /// <summary>展示时区 IANA 标识（默认 Asia/Shanghai）</summary>
    public string TimeZone { get; set; } = "Asia/Shanghai";

    /// <summary>解析时区；非法标识回退 UTC，不阻断导出</summary>
    public TimeZoneInfo Resolve()
        => TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;
}
