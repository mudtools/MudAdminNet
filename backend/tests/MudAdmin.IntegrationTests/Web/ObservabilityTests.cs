using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using OpenTelemetry.Metrics;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Serialization.Translation;
using MudAdmin.Hosting.Configuration;
using MudAdmin.Hosting.Observability;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Diagnostics;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;

using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;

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

    [Fact]
    public void 启用后应订阅注册表内全部Meter与ActivitySource()
    {
        // 先触发各域指标的静态仪器创建，再启动监听收集已发布仪器
        AggregateEventMetrics.OnTracked();
        OperLogMetrics.OnWritten();
        TranslationMetrics.Record("workflow", "success", TimeSpan.Zero);
        AiToolMetrics.CallCount.Add(1);
        AiChatMetrics.OnMemoryRecall(1d, "hit");
        AiKnowledgeMetrics.OnIndexingRetry();
        WorkflowTelemetry.RecordInstanceStarted();

        var instruments = new List<Instrument>();
        using (var listener = new MeterListener
        {
            InstrumentPublished = (instrument, _) =>
            {
                if (TelemetryNames.Meters.Contains(instrument.Meter.Name))
                {
                    instruments.Add(instrument);
                }
            }
        })
        {
            listener.Start();
        }

        Assert.NotEmpty(instruments);
        foreach (var meterName in TelemetryNames.Meters)
        {
            Assert.Contains(instruments, instrument => instrument.Meter.Name == meterName);
        }

        // OTel SDK 无 reader 时不启用测量；开 ConsoleExporter 构建 MeterProvider 完成 AddMeter 订阅
        var services = Build(new Dictionary<string, string?>
        {
            [ObservabilityOptions.SectionName + ":Enabled"] = "true",
            [ObservabilityOptions.SectionName + ":ConsoleExporter"] = "true"
        });
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<MeterProvider>();
        // ActivitySource 订阅在 TracerProvider 构建时生效
        provider.GetRequiredService<OpenTelemetry.Trace.TracerProvider>();

        Assert.All(instruments, instrument =>
            Assert.True(instrument.Enabled, $"仪器 {instrument.Meter.Name}/{instrument.Name} 未被订阅"));
        Assert.True(WorkflowTelemetry.ActivitySource.HasListeners(), "MudAdmin.Workflow ActivitySource 未被订阅");
    }

    [Fact]
    public void 端点非法时选项校验应失败()
    {
        var result = new ObservabilityOptionsValidator().Validate(null,
            new ObservabilityOptions { Enabled = true, OtlpEndpoint = "ftp://collector:4317" });

        Assert.True(result.Failed);
        Assert.NotEmpty(result.Failures);
    }

    [Fact]
    public void 禁用可观测时非法端点不应阻断()
    {
        var result = new ObservabilityOptionsValidator().Validate(null,
            new ObservabilityOptions { Enabled = false, OtlpEndpoint = "not a uri" });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void 注册期发现非法端点应直接失败()
    {
        var original = Environment.GetEnvironmentVariable(ObservabilityOptions.OtlpEndpointEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(ObservabilityOptions.OtlpEndpointEnvironmentVariable, null);

            Assert.Throws<InvalidOperationException>(() =>
            {
                var services = Build(new Dictionary<string, string?>
                {
                    [ObservabilityOptions.SectionName + ":Enabled"] = "true",
                    [ObservabilityOptions.SectionName + ":OtlpEndpoint"] = "not a uri"
                });
                using var provider = services.BuildServiceProvider();
                provider.GetRequiredService<MeterProvider>();
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(ObservabilityOptions.OtlpEndpointEnvironmentVariable, original);
        }
    }

    [Fact]
    public void Serilog装配应清空默认提供程序并注册唯一提供器()
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();

        var returned = builder.AddMudAdminSerilogLogging("test-service");

        Assert.Same(builder, returned);
        using var host = builder.Build();
        var providers = host.Services.GetServices<Microsoft.Extensions.Logging.ILoggerProvider>().ToList();
        // ClearProviders 生效：没有任何外部 MEL 提供器残留（含默认 Console）
        Assert.Empty(providers);
        // Serilog 装配以 SerilogLoggerFactory 顶替 ILoggerFactory，日志统一进 Serilog 管道
        var factory = host.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>();
        Assert.Contains("Serilog", factory.GetType().FullName, StringComparison.Ordinal);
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

    [Fact]
    public void Serilog输出模板应把富化器注入的TraceId渲染进文本()
    {
        var events = new List<LogEvent>();
        using var logger = new LoggerConfiguration()
            .Enrich.With<TraceIdEnricher>()
            .WriteTo.Sink(new DelegateSink(events.Add))
            .CreateLogger();
        var activity = new Activity("test-access").SetIdFormat(ActivityIdFormat.W3C).Start();
        try
        {
            logger.Information("测试消息");
        }
        finally
        {
            activity.Stop();
        }

        var evt = Assert.Single(events);
        var formatter = new MessageTemplateTextFormatter(SerilogHostingExtensions.OutputTemplate,
            CultureInfo.InvariantCulture);
        using var writer = new StringWriter();
        formatter.Format(evt, writer);
        var text = writer.ToString();

        Assert.Contains(activity.TraceId.ToString(), text, StringComparison.Ordinal);
        Assert.Contains("测试消息", text, StringComparison.Ordinal);
        Assert.Equal(100L * 1024 * 1024, SerilogHostingExtensions.FileSizeLimitBytes);
    }

    [Fact]
    public void LoggingLevelBridge过滤框架Information但不应过滤访问日志类别()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Information",
            ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning"
        }).Build();
        var events = new List<LogEvent>();
        var configurationBuilder = new LoggerConfiguration();
        LoggingLevelBridge.Apply(configurationBuilder, configuration);
        using var logger = configurationBuilder.WriteTo.Sink(new DelegateSink(events.Add)).CreateLogger();

        logger.ForContext("SourceContext", "Microsoft.AspNetCore.Hosting.Diagnostics").Information("Request starting");
        logger.ForContext("SourceContext", "MudAdmin.Api.Middleware.AccessLogMiddleware").Information("访问日志摘要");
        logger.ForContext("SourceContext", "Microsoft.AspNetCore.Authentication.JwtBearer").Error("认证异常");

        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e.RenderMessage(CultureInfo.InvariantCulture).Contains("访问日志摘要", StringComparison.Ordinal));
        Assert.Contains(events, e => e.Level == LogEventLevel.Error);
    }

    [Theory]
    [InlineData(true, false, "http://localhost:4317", false)]
    [InlineData(false, true, "http://localhost:4317", false)]
    [InlineData(true, true, null, false)]
    [InlineData(true, true, "  ", false)]
    [InlineData(true, true, "http://localhost:4317", true)]
    public void 日志OTLP出口仅在启用且端点有效时追加(bool enabled, bool logsToOtlp, string? endpoint, bool expect)
    {
        using var env = EnvScope.Clear(ObservabilityOptions.OtlpEndpointEnvironmentVariable);
        var options = new ObservabilityOptions { Enabled = enabled, LogsToOtlp = logsToOtlp, OtlpEndpoint = endpoint };

        var actual = SerilogHostingExtensions.TryResolveOtlpLogSink(options, out var uri, out var level);

        Assert.Equal(expect, actual);
        if (expect)
        {
            Assert.Equal(new Uri(endpoint!), uri);
            Assert.Equal(LogEventLevel.Information, level);
        }
    }

    [Theory]
    [InlineData("Warning", LogEventLevel.Warning)]
    [InlineData(null, LogEventLevel.Information)]
    [InlineData("不是级别", LogEventLevel.Information)]
    public void 日志OTLP出口级别缺失或非法时回落Information(string? configured, LogEventLevel expected)
    {
        var options = new ObservabilityOptions
        {
            Enabled = true,
            LogsToOtlp = true,
            OtlpEndpoint = "http://localhost:4317",
            LogsMinimumLevel = configured
        };

        Assert.True(SerilogHostingExtensions.TryResolveOtlpLogSink(options, out _, out var level));
        Assert.Equal(expected, level);
    }

    private sealed class EnvScope : IDisposable
    {
        private readonly string _name;
        private readonly string? _original;

        private EnvScope(string name)
        {
            _name = name;
            _original = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, null);
        }

        public static EnvScope Clear(string name) => new(name);

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _original);
    }

    private sealed class DelegateSink(Action<LogEvent> write) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => write(logEvent);
    }
}
