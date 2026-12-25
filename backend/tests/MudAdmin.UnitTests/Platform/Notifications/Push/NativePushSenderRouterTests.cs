using System.Net.Http;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Push;
using MudAdmin.Platform;
using MudAdmin.Http.Outbound;
using MudAdmin.Infrastructure.Abstractions.Http;
using MudAdmin.Platform.Notifications.Push;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Notifications.Push;

public class NativePushSenderRouterTests
{
    [Fact]
    public async Task 应按平台路由并跳过未知平台()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var fcmHandler = new StubHandler((request, _) =>
            {
                var response = request.RequestUri!.Host == "oauth2.googleapis.com"
                    ? NativePushTestData.Json(System.Net.HttpStatusCode.OK,
                        """{"access_token":"fcm-access-token","expires_in":3600}""")
                    : NativePushTestData.Json(System.Net.HttpStatusCode.OK, "{}");
                return Task.FromResult(response);
            });
            var apnsHandler = new StubHandler((_, _) => Task.FromResult(
                new HttpResponseMessage(System.Net.HttpStatusCode.OK)));
            var options = NativePushTestData.Options(privateKey);
            var monitor = new StubOptionsMonitor<NativePushOptions>(options);
            using var fcm = new FcmPushSender(
                new StubOutboundHttp(fcmHandler), monitor, TimeProvider.System,
                NullLogger<FcmPushSender>.Instance);
            var apns = new ApnsPushSender(
                new StubOutboundHttp(apnsHandler), monitor, TimeProvider.System,
                NullLogger<ApnsPushSender>.Instance);
            var router = new NativePushSenderRouter(monitor, fcm, apns);

            await router.SendAsync(NativePushTestData.Target(" Android "), NativePushTestData.Message());
            await router.SendAsync(NativePushTestData.Target("IOS"), NativePushTestData.Message());
            await router.SendAsync(NativePushTestData.Target("windows"), NativePushTestData.Message());

            Assert.Equal(2, fcmHandler.Requests.Count);
            Assert.Single(apnsHandler.Requests);
            Assert.Equal("fcm.googleapis.com",
                fcmHandler.Requests[^1].Uri.Host);
            Assert.Equal("api.push.apple.com", apnsHandler.Requests[^1].Uri.Host);
        }
    }

    [Fact]
    public async Task 禁用时路由器应直接跳过两个供应商()
    {
        var (privateKey, key) = NativePushTestData.CreateKey();
        using (key)
        {
            var handler = new StubHandler((_, _) => throw new InvalidOperationException("不应发送请求"));
            var monitor = new StubOptionsMonitor<NativePushOptions>(
                NativePushTestData.Options(privateKey, enabled: false));
            using var fcm = new FcmPushSender(
                new StubOutboundHttp(handler), monitor, TimeProvider.System,
                NullLogger<FcmPushSender>.Instance);
            var apns = new ApnsPushSender(
                new StubOutboundHttp(handler), monitor, TimeProvider.System,
                NullLogger<ApnsPushSender>.Instance);
            var router = new NativePushSenderRouter(monitor, fcm, apns);

            Assert.Empty(await router.SendAsync(
                NativePushTestData.Target("android"), NativePushTestData.Message()));
            Assert.Empty(await router.SendAsync(
                NativePushTestData.Target("ios"), NativePushTestData.Message()));
            Assert.Empty(handler.Requests);
        }
    }

    [Fact]
    public async Task 平台装配应注册原生推送选项与启动校验()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["NativePush:Enabled"] = "false"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudAdminPlatform(configuration);
        services.AddMudAdminOutboundHttp();
        using var provider = services.BuildServiceProvider();

        var sender = provider.GetRequiredService<INativePushSender>();
        var options = provider.GetRequiredService<IOptions<NativePushOptions>>();
        var validationError = await Record.ExceptionAsync(() => ValidateStartupAsync(provider));

        Assert.IsType<NativePushSenderRouter>(sender);
        Assert.False(options.Value.Enabled);
        Assert.Null(validationError);
        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(IValidateOptions<NativePushOptions>)
            && descriptor.ImplementationType == typeof(NativePushOptionsValidator));
    }

    [Fact]
    public async Task 开启但未配置供应商时启动校验应失败()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["NativePush:Enabled"] = "true"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudAdminPlatform(configuration);
        using var provider = services.BuildServiceProvider();

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() =>
            ValidateStartupAsync(provider));

        Assert.Contains("至少配置", exception.Message, StringComparison.Ordinal);
    }

    // net11 起 IStartupValidator 过时（SYSLIB0066），改用 IAsyncStartupValidator；net10 仍走同步校验。
    private static async Task ValidateStartupAsync(IServiceProvider provider)
    {
#if NET11_0_OR_GREATER
        await provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);
#else
        provider.GetRequiredService<IStartupValidator>().Validate();
        await Task.CompletedTask;
#endif
    }
}