using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using RuoYi.Infrastructure.Observability;
using RuoYi.SharedKernel.Options;

namespace RuoYi.IntegrationTests;

/// <summary>
/// 可观测装配（docs §7.1/§7.2）：启用时注册 TracerProvider/MeterProvider（含 ASP.NET Core/HTTP/Runtime 埋点），
/// 关闭时完全不注册，避免在无采集需求的部署里引入后台开销。
/// </summary>
public sealed class ObservabilityTests
{
    private const string TracerProvider = "OpenTelemetry.Trace.TracerProvider";
    private const string MeterProvider = "OpenTelemetry.Metrics.MeterProvider";

    private static ServiceCollection Build(IDictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRuoYiObservability(configuration, "test-service");
        return services;
    }

    [Fact]
    public void 启用时应注册追踪与指标提供器()
    {
        var services = Build(new Dictionary<string, string?>
        {
            [ObservabilityOptions.SectionName + ":Enabled"] = "true"
        });

        Assert.Contains(services, descriptor => descriptor.ServiceType.FullName == TracerProvider);
        Assert.Contains(services, descriptor => descriptor.ServiceType.FullName == MeterProvider);
    }

    [Fact]
    public void 关闭时不应注册任何提供器()
    {
        var services = Build(new Dictionary<string, string?>
        {
            [ObservabilityOptions.SectionName + ":Enabled"] = "false"
        });

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType.FullName == TracerProvider);
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType.FullName == MeterProvider);
    }

    [Fact]
    public void 配置应绑定到选项()
    {
        var services = Build(new Dictionary<string, string?>
        {
            [ObservabilityOptions.SectionName + ":Enabled"] = "true",
            [ObservabilityOptions.SectionName + ":ServiceName"] = "ruoyi-api",
            [ObservabilityOptions.SectionName + ":ConsoleExporter"] = "true"
        });

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ObservabilityOptions>>().Value;

        Assert.True(options.Enabled);
        Assert.Equal("ruoyi-api", options.ServiceName);
        Assert.True(options.ConsoleExporter);
    }
}
