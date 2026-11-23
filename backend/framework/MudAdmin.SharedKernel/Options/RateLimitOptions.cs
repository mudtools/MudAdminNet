namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 端点限流配置（配置节 <c>RateLimit</c>）：特性 <c>[RateLimit]</c> 保留"每端点相对权重"，
/// 这里只提供全局开关、缩放与兜底值，避免把 4 个端点阈值搬进配置文件造成漂移。
/// </summary>
public sealed class RateLimitOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "RateLimit";

    /// <summary>总开关（false = 全站跳过限流，应急/压测用）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>特性阈值的全局缩放百分比（100 = 原样，200 = 放宽一倍，50 = 收紧一半）</summary>
    public int ScalePercent { get; set; } = 100;

    /// <summary>特性未显式给出 Count 时的兜底次数</summary>
    public int DefaultCount { get; set; } = 100;

    /// <summary>特性未显式给出 Seconds 时的兜底窗口（秒）</summary>
    public int DefaultSeconds { get; set; } = 60;
}
