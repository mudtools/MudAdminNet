namespace MudAdmin.SharedKernel.Utils;

/// <summary>
/// 时段问候工具（对应源 <c>DateUtils.getTodayHour</c>）：把"已换算到展示时区"的时刻映射为时段词。
/// <para>
/// 纯函数、无时钟依赖：时刻由调用方（宿主层）经注入的 <see cref="TimeProvider"/> 获取并按
/// <c>Display:TimeZone</c> 换算后传入，避免领域工具自行取当前时间（禁止本地时钟原语）。
/// </para>
/// </summary>
public static class GreetingUtils
{
    /// <summary>
    /// 时段问候：0–6 凌晨 / 7–11 上午 / 12 中午 / 13–18 下午 / 19–23 晚上。
    /// 边界与源端严格一致（6 点仍属凌晨、12 点单列中午、18 点仍属下午）。
    /// </summary>
    /// <param name="localTime">已换算到展示时区的本地时刻（带偏移）</param>
    public static string DayPeriod(DateTimeOffset localTime)
        => localTime.Hour switch
        {
            <= 6 => "凌晨",
            < 12 => "上午",
            12 => "中午",
            <= 18 => "下午",
            _ => "晚上"
        };
}
