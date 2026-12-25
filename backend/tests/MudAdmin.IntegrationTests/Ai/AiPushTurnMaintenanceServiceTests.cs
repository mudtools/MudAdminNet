using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Ai.Runtime;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// Push 运行态维护服务（docs/需求说明-05-AI.md）：验证回收循环确实落到库侧 CAS 归位，
/// 批大小与时间源口径正确；服务只在 Ai:Push:Enabled=true 时由组合根注册。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiPushTurnMaintenanceServiceTests
{
    [Fact]
    public async Task 单轮回收按批大小调用库侧归位()
    {
        var store = Substitute.For<IAiPushTurnStore>();
        store.ReclaimExpiredLeasesAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(2);

        var services = new ServiceCollection();
        services.AddSingleton(store);
        await using var provider = services.BuildServiceProvider();
        var service = new AiPushTurnMaintenanceService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            Options.Create(new AiOptions()),
            NullLogger<AiPushTurnMaintenanceService>.Instance);

        var reclaimed = await service.ReclaimOnceAsync(CancellationToken.None);

        Assert.Equal(2, reclaimed);
        await store.Received(1).ReclaimExpiredLeasesAsync(
            Arg.Any<DateTime>(), Arg.Is<int>(size => size > 0), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 库侧无过期行时不产生额外调用以外的副作用()
    {
        var store = Substitute.For<IAiPushTurnStore>();
        store.ReclaimExpiredLeasesAsync(Arg.Any<DateTime>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(0);

        var services = new ServiceCollection();
        services.AddSingleton(store);
        await using var provider = services.BuildServiceProvider();
        var service = new AiPushTurnMaintenanceService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            Options.Create(new AiOptions()),
            NullLogger<AiPushTurnMaintenanceService>.Instance);

        Assert.Equal(0, await service.ReclaimOnceAsync(CancellationToken.None));
    }
}
