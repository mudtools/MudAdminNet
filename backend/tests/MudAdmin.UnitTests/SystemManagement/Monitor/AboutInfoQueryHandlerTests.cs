using MudAdmin.Application.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;

namespace MudAdmin.UnitTests.SystemManagement.Monitor;

/// <summary>后端服务信息 Handler（GET /system/about）：只读采集，不依赖数据库与缓存。</summary>
public sealed class AboutInfoQueryHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 9, 30, 0, TimeSpan.Zero);

    private static AboutInfoQueryHandler Handler()
        => new(new FixedTimeProvider(Now));

    [Fact]
    public async Task 应返回运行环境与运行时信息()
    {
        var info = await Handler().Handle(new GetAboutInfoQuery("Production"), CancellationToken.None);

        Assert.Equal("Production", info.Environment);
        Assert.Equal(Now, info.ServerTime);
        Assert.False(string.IsNullOrWhiteSpace(info.MachineName));
        Assert.False(string.IsNullOrWhiteSpace(info.FrameworkDescription));
        Assert.False(string.IsNullOrWhiteSpace(info.OsDescription));
        Assert.False(string.IsNullOrWhiteSpace(info.TimeZone));
        Assert.True(info.UptimeSeconds >= 0);
    }

    [Fact]
    public async Task 应采集已发布的后端关键组件版本()
    {
        var info = await Handler().Handle(new GetAboutInfoQuery("Development"), CancellationToken.None);

        Assert.Equal("Development", info.Environment);
        Assert.Contains(info.Components, item => item.Name == "MudAdmin.Identity");
        Assert.Contains(info.Components, item => item.Name == "MudAdmin.Documents");
        Assert.Contains(info.Components, item => item.Name == "FreeSql");
        Assert.All(info.Components, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Name));
            Assert.False(string.IsNullOrWhiteSpace(item.Version));
            Assert.False(string.IsNullOrWhiteSpace(item.Description));
            Assert.DoesNotContain('+', item.Version);
        });
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
