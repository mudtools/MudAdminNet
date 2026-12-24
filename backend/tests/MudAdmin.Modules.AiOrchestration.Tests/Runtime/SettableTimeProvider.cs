namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 可拨动时钟：指标耗时类断言需要确定性的起止时刻，避免依赖系统墙钟导致用例不稳定。
/// </summary>
internal sealed class SettableTimeProvider : TimeProvider
{
    public SettableTimeProvider(DateTime utcNow)
        => Now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);

    public DateTime Now { get; set; }

    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}
