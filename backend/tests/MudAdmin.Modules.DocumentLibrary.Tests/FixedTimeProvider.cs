namespace MudAdmin.Modules.DocumentLibrary.Tests;

/// <summary>固定 UTC 时钟，避免业务代码或测试断言受宿主时区影响。</summary>
public sealed class FixedTimeProvider(DateTime nowUtc) : TimeProvider
{
    public FixedTimeProvider(DateTimeOffset nowUtc) : this(nowUtc.UtcDateTime)
    {
    }

    public DateTime CurrentUtc { get; set; } = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);

    public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(CurrentUtc, DateTimeKind.Utc));

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
}
