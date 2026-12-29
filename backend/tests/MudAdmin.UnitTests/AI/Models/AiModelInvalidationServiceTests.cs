using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.AI;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.AI.Runtime;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Models;
namespace MudAdmin.UnitTests.AI.Models;

public sealed class AiModelInvalidationServiceTests
{
    [Fact]
    public void 模型失效宿主服务与重连处理器应共用同一实例()
    {
        var bus = Substitute.For<IPubSubBus>();
        var registry = new AiModelRegistry(Substitute.For<IScopedPortResolver>(),
            Substitute.For<IAiChatClientProvider>(), bus, NullLogger<AiModelRegistry>.Instance);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(registry);
        services.AddSingleton(bus);
        services.AddSingleton(Options.Create(new RedisOptions()));
        services.AddMudAdminAiModelInvalidation();
        using var provider = services.BuildServiceProvider();

        var service = provider.GetRequiredService<AiModelInvalidationService>();
        var hosted = Assert.Single(provider.GetServices<IHostedService>());
        var handler = Assert.Single(provider.GetServices<IConnectionSwappedHandler>());

        Assert.Same(service, hosted);
        Assert.Same(service, handler);
    }

    [Fact]
    public async Task 首次安装未配置缓存时重连处理器仍应补订阅()
    {
        var bus = Substitute.For<IPubSubBus>();
        var registry = new AiModelRegistry(Substitute.For<IScopedPortResolver>(),
            Substitute.For<IAiChatClientProvider>(), bus, NullLogger<AiModelRegistry>.Instance);
        var service = new AiModelInvalidationService(registry, bus,
            Options.Create(new RedisOptions()), NullLogger<AiModelInvalidationService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await bus.DidNotReceive().SubscribeAsync(Arg.Any<string>(), Arg.Any<Func<string, CancellationToken, Task>>(),
            Arg.Any<CancellationToken>());

        await service.OnConnectionSwappedAsync(CancellationToken.None);

        await bus.Received(1).SubscribeAsync(AiModelRegistry.ChangedChannel,
            Arg.Any<Func<string, CancellationToken, Task>>(), Arg.Any<CancellationToken>());
    }
}
