using System.Diagnostics.Metrics;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using OpenTelemetry.Metrics;

using MudAdmin.Infrastructure.Observability;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 可观测装配（docs/需求说明-01-系统基础设施.md）：启用时注册 TracerProvider/MeterProvider（含 ASP.NET Core/HTTP/Runtime 埋点），
/// 关闭时完全不注册，避免在无采集需求的部署里引入后台开销。
/// </summary>
[Trait("Category", "Component")]
public sealed class ObservabilityTests
{
    private const string TracerProvider = "OpenTelemetry.Trace.TracerProvider";
    private const string MeterProvider = "OpenTelemetry.Metrics.MeterProvider";

    private static ServiceCollection Build(IDictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMudAdminObservability(configuration, "test-service");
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
            [ObservabilityOptions.SectionName + ":ServiceName"] = "mudadmin-api",
            [ObservabilityOptions.SectionName + ":ConsoleExporter"] = "true"
        });

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<ObservabilityOptions>>().Value;

        Assert.True(options.Enabled);
        Assert.Equal("mudadmin-api", options.ServiceName);
        Assert.True(options.ConsoleExporter);
    }

    [Fact]
    public void 启用时应订阅持久化指标Meter()
    {
        // OTel SDK 无 reader 时不启用仪器测量，故开 ConsoleExporter 使 Enabled 判定有意义
        var services = Build(new Dictionary<string, string?>
        {
            [ObservabilityOptions.SectionName + ":Enabled"] = "true",
            [ObservabilityOptions.SectionName + ":ConsoleExporter"] = "true"
        });

        // 捕获 MudAdmin.Persistence 的聚合登记计数器（不启用测量，避免自身影响 Enabled 判定）
        Instrument? tracked = null;
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, _) =>
            {
                if (instrument.Meter.Name == MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.MeterName
                    && instrument.Name == "mudadmin.aggregate_events.tracked")
                {
                    tracked = instrument;
                }
            }
        };
        listener.Start();
        MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnTracked();
        Assert.NotNull(tracked);

        // MeterProvider 构建即完成 AddMeter 订阅；订阅后计数器测量被启用
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<MeterProvider>();
        Assert.True(tracked!.Enabled);
    }

    #region OTLP 端点优先级（docs/需求说明-01-系统基础设施.md）

    [Fact]
    public void 显式配置端点应优先于环境变量()
    {
        var original = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
        try
        {
            Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", "http://env:4317");
            var options = new ObservabilityOptions { OtlpEndpoint = "http://config:4317" };

            Assert.Equal("http://config:4317", options.ResolveOtlpEndpoint());
        }
        finally
        {
            Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", original);
        }
    }

    [Fact]
    public void 无显式配置时应回退环境变量()
    {
        var original = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
        try
        {
            Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", "http://env:4317");
            var options = new ObservabilityOptions { OtlpEndpoint = null };

            Assert.Equal("http://env:4317", options.ResolveOtlpEndpoint());
        }
        finally
        {
            Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", original);
        }
    }

    [Fact]
    public void 配置与环境变量皆空时应返回空()
    {
        var original = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
        try
        {
            Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", null);
            var options = new ObservabilityOptions { OtlpEndpoint = "  " };

            Assert.Null(options.ResolveOtlpEndpoint());
        }
        finally
        {
            Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", original);
        }
    }

    [Fact]
    public void 配置OTLP端点时仍应注册提供器()
    {
        var services = Build(new Dictionary<string, string?>
        {
            [ObservabilityOptions.SectionName + ":Enabled"] = "true",
            [ObservabilityOptions.SectionName + ":OtlpEndpoint"] = "http://localhost:4317"
        });

        Assert.Contains(services, descriptor => descriptor.ServiceType.FullName == TracerProvider);
        Assert.Contains(services, descriptor => descriptor.ServiceType.FullName == MeterProvider);
    }

    #endregion
}
