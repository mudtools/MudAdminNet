using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

using MudAdmin.Hosting.Configuration;
using MudAdmin.SharedKernel.Diagnostics;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Observability;

/// <summary>
/// OpenTelemetry 装配（docs/需求说明-01-系统基础设施.md：Activity/Meter + Aspire Dashboard 或 Prometheus/Grafana）：
/// 统一资源标识，按 <see cref="TelemetryNames"/> 注册表订阅全部自定义 ActivitySource/Meter 与出站 HTTP/运行时埋点；
/// ASP.NET Core 埋点由 Web 宿主通过回调追加，避免基础设施层依赖 MVC 管道。
/// 导出器按需接入：默认不导出，配置 <c>Observability:ConsoleExporter=true</c> 可本地排障。
/// </summary>
public static class ObservabilityExtensions
{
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
        services.AddOptions<ObservabilityOptions>()
            .Bind(configuration.GetSection(ObservabilityOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ObservabilityOptions>,
            ObservabilityOptionsValidator>());

        var options = configuration.GetSection(ObservabilityOptions.SectionName).Get<ObservabilityOptions>()
                      ?? new ObservabilityOptions();
        if (!options.Enabled)
        {
            return services;
        }

        if (!ObservabilityOptions.TryParseOtlpEndpoint(options.ResolveOtlpEndpoint(), out var otlpUri, out var endpointError))
        {
            throw new InvalidOperationException(endpointError);
        }

        var serviceName = string.IsNullOrWhiteSpace(options.ServiceName) ? defaultServiceName : options.ServiceName!;

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing.AddSource([.. TelemetryNames.ActivitySources])
                    .AddHttpClientInstrumentation();
                configureTracing?.Invoke(tracing);
                if (options.ConsoleExporter)
                {
                    tracing.AddConsoleExporter();
                }
                if (otlpUri is not null)
                {
                    tracing.AddOtlpExporter(o => o.Endpoint = otlpUri);
                }
            })
            .WithMetrics(metrics =>
            {
                // 由 TelemetryNames 注册表驱动全量订阅，新增 Meter 只需登记即可被采集
                metrics.AddMeter([.. TelemetryNames.Meters])
                    .AddHttpClientInstrumentation().AddRuntimeInstrumentation();
                configureMetrics?.Invoke(metrics);
                if (options.ConsoleExporter)
                {
                    metrics.AddConsoleExporter();
                }
                if (otlpUri is not null)
                {
                    metrics.AddOtlpExporter(o => o.Endpoint = otlpUri);
                }
            });

        return services;
    }
}
