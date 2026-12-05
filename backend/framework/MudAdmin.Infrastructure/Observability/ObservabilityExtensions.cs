using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace MudAdmin.Infrastructure.Observability;

/// <summary>
/// OpenTelemetry 装配（docs/需求说明-01-系统基础设施.md：Activity/Meter + Aspire Dashboard 或 Prometheus/Grafana）：
/// 统一资源标识、自定义 ActivitySource/Meter 与出站 HTTP/运行时埋点；
/// ASP.NET Core 埋点由 Web 宿主通过回调追加，避免基础设施层依赖 MVC 管道。
/// 导出器按需接入：默认不导出，配置 <c>Observability:ConsoleExporter=true</c> 可本地排障。
/// </summary>
public static class ObservabilityExtensions
{
    /// <summary>本端自定义 ActivitySource 名（业务可 <c>ActivitySource.StartActivity</c> 复用）</summary>
    public const string ActivitySourceName = "MudAdmin";

    /// <summary>本端自定义 Meter 名（业务指标挂载点）</summary>
    public const string MeterName = "MudAdmin";

    /// <summary>
    /// 注册可观测能力（配置节 <c>Observability</c>）。
    /// </summary>
    /// <param name="configureTracing">宿主追加 TracerProvider 配置（如 ASP.NET Core 埋点）</param>
    /// <param name="configureMetrics">宿主追加 MeterProvider 配置</param>
    public static IServiceCollection AddMudAdminObservability(this IServiceCollection services,
        IConfiguration configuration, string defaultServiceName,
        Action<TracerProviderBuilder>? configureTracing = null,
        Action<MeterProviderBuilder>? configureMetrics = null)
    {
        services.Configure<ObservabilityOptions>(configuration.GetSection(ObservabilityOptions.SectionName));
        var options = configuration.GetSection(ObservabilityOptions.SectionName).Get<ObservabilityOptions>()
                      ?? new ObservabilityOptions();
        if (!options.Enabled)
        {
            return services;
        }

        var serviceName = string.IsNullOrWhiteSpace(options.ServiceName) ? defaultServiceName : options.ServiceName!;
        var otlpEndpoint = options.ResolveOtlpEndpoint();

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing.AddSource(ActivitySourceName)
                    .AddSource(MudAdmin.SharedKernel.Diagnostics.WorkflowTelemetryNames.ActivitySourceName)
                    .AddHttpClientInstrumentation();
                configureTracing?.Invoke(tracing);
                if (options.ConsoleExporter)
                {
                    tracing.AddConsoleExporter();
                }
                if (!string.IsNullOrWhiteSpace(otlpEndpoint))
                {
                    tracing.AddOtlpExporter(o => o.Endpoint = new Uri(otlpEndpoint));
                }
            })
            .WithMetrics(metrics =>
            {
                // 自定义 Meter 全量订阅：MudAdmin（业务挂载点）+ MudAdmin.Persistence（聚合事件/Outbox 指标）
                metrics.AddMeter(MeterName)
                    .AddMeter(MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.MeterName)
                    .AddMeter(MudAdmin.SharedKernel.Diagnostics.WorkflowTelemetryNames.MeterName)
                    .AddHttpClientInstrumentation().AddRuntimeInstrumentation();
                configureMetrics?.Invoke(metrics);
                if (options.ConsoleExporter)
                {
                    metrics.AddConsoleExporter();
                }
                if (!string.IsNullOrWhiteSpace(otlpEndpoint))
                {
                    metrics.AddOtlpExporter(o => o.Endpoint = new Uri(otlpEndpoint));
                }
            });

        return services;
    }
}
