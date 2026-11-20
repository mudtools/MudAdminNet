using RuoYi.SharedKernel.Utils;

namespace RuoYi.Api.Helpers;

/// <summary>
/// 查询区间统一解析（源端 params[beginTime]/params[endTime] 语义）：
/// 统一返回**半开区间** [BeginUtc, EndExclusiveUtc)——索引友好，且结束日为纯日期时自动扩到次日 00:00，
/// 彻底解决「选中结束日当天记录丢失」。无偏移输入按 UTC 语义归一（存储基准为 UTC）。
/// </summary>
public readonly record struct QueryDateRange(DateTime? BeginUtc, DateTime? EndExclusiveUtc)
{
    /// <summary>解析起止文本（支持 yyyy-MM-dd、yyyy-MM-dd HH:mm:ss、ISO 8601）</summary>
    public static QueryDateRange Parse(string? begin, string? end)
        => new(Begin(begin), EndExclusive(end));

    /// <summary>下界（含）：纯日期取当日 00:00</summary>
    public static DateTime? Begin(string? text)
        => DateUtils.TryParseDateTime(text) is { } value ? DateUtils.EnsureUtc(value.Value) : null;

    /// <summary>上界（不含）：纯日期自动 +1 天；带时间按原值</summary>
    public static DateTime? EndExclusive(string? text)
        => DateUtils.TryParseDateTime(text) is { } value
            ? DateUtils.EnsureUtc(value.IsDateOnly ? value.Value.AddDays(1) : value.Value)
            : null;
}
