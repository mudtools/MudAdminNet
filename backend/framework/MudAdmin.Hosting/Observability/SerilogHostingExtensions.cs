using System.Globalization;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Serilog;
using Serilog.Events;
using Serilog.Sinks.OpenTelemetry;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Observability;

/// <summary>
/// Serilog 宿主装配（四宿主共用）：先清空 MEL 默认 provider，再注册 Console + 主文件 + 独立 error 文件三 sink；
/// 级别经 <see cref="LoggingLevelBridge"/> 从 <c>Logging:LogLevel</c> 映射，并统一附加 <see cref="TraceIdEnricher"/>。
/// 文件前缀由宿主传入（api / worker / aiworker / worker-merged），文件按天与单卷 100MB 双滚动、按 30 天保留。
/// 可选 OTLP 出口：<c>Observability:LogsToOtlp=true</c> 时把日志（含访问摘要与 TraceId）经 OTLP 送入集中日志平台。
/// </summary>
public static class SerilogHostingExtensions
{
    /// <summary>文本输出模板：默认模板不渲染自定义属性，必须显式带 {TraceId} 才能把关联 ID 写进控制台与文件。</summary>
    internal const string OutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] [{TraceId}] {Message:lj}{NewLine}{Exception}";

    /// <summary>单文件大小上限 100MB：配合 rollOnFileSizeLimit 避免默认 1GB 写满后当天静默丢日志。</summary>
    internal const long FileSizeLimitBytes = 100L * 1024 * 1024;

    private static readonly TimeSpan RetainedFileTimeLimit = TimeSpan.FromDays(30);

    /// <summary>按宿主前缀装配 Serilog 日志管道，返回同一 builder 以便链式调用。</summary>
    public static IHostApplicationBuilder AddMudAdminSerilogLogging(this IHostApplicationBuilder builder,
        string filePrefix)
    {
        builder.Logging.ClearProviders();
        builder.Services.AddSerilog((services, cfg) =>
        {
            var configuration = services.GetRequiredService<IConfiguration>();
            LoggingLevelBridge.Apply(cfg, configuration);
            // 大小滚动开启后文件数不受「按天 1 个」约束，故不设 retainedFileCountLimit，改由 retainedFileTimeLimit 控天数
            cfg.Enrich.FromLogContext()
                .Enrich.With<TraceIdEnricher>()
                .WriteTo.Console(outputTemplate: OutputTemplate, formatProvider: CultureInfo.InvariantCulture)
                .WriteTo.File($"logs/{filePrefix}-.log",
                    outputTemplate: OutputTemplate,
                    formatProvider: CultureInfo.InvariantCulture,
                    rollingInterval: RollingInterval.Day,
                    fileSizeLimitBytes: FileSizeLimitBytes,
                    rollOnFileSizeLimit: true,
                    retainedFileCountLimit: null,
                    retainedFileTimeLimit: RetainedFileTimeLimit)
                .WriteTo.File($"logs/{filePrefix}-error-.log",
                    restrictedToMinimumLevel: LogEventLevel.Error,
                    outputTemplate: OutputTemplate,
                    formatProvider: CultureInfo.InvariantCulture,
                    rollingInterval: RollingInterval.Day,
                    fileSizeLimitBytes: FileSizeLimitBytes,
                    rollOnFileSizeLimit: true,
                    retainedFileCountLimit: null,
                    retainedFileTimeLimit: RetainedFileTimeLimit);

            AddOtlpLogSink(cfg, configuration, filePrefix);
        });

        return builder;
    }

    /// <summary>
    /// 判定是否应追加 OTLP 日志出口（纯决策，便于单测）：要求 Enabled 与 LogsToOtlp 同为真且端点可解析。
    /// 端点来源复用 <see cref="ObservabilityOptions.ResolveOtlpEndpoint"/>（显式配置或 OTEL_EXPORTER_OTLP_ENDPOINT），
    /// 与 trace/metrics 同源；级别取 LogsMinimumLevel，缺省 Information。
    /// </summary>
    internal static bool TryResolveOtlpLogSink(ObservabilityOptions options, out Uri endpoint,
        out LogEventLevel minimumLevel)
    {
        endpoint = null!;
        minimumLevel = LogEventLevel.Information;

        if (options is not { Enabled: true, LogsToOtlp: true })
        {
            return false;
        }

        if (!ObservabilityOptions.TryParseOtlpEndpoint(options.ResolveOtlpEndpoint(), out var uri, out _)
            || uri is null)
        {
            return false;
        }

        endpoint = uri;
        minimumLevel = Enum.TryParse<LogEventLevel>(options.LogsMinimumLevel, ignoreCase: true, out var level)
            ? level
            : LogEventLevel.Information;
        return true;
    }

    /// <summary>条件追加 OTLP 日志出口；端点非法时不在此处抛错，由启动期 <c>ObservabilityOptionsValidator</c> 统一 fail-fast。</summary>
    private static void AddOtlpLogSink(LoggerConfiguration cfg, IConfiguration configuration, string defaultServiceName)
    {
        var options = configuration.GetSection(ObservabilityOptions.SectionName).Get<ObservabilityOptions>();
        if (options is null || !TryResolveOtlpLogSink(options, out var endpoint, out var minimumLevel))
        {
            return;
        }

        var serviceName = string.IsNullOrWhiteSpace(options.ServiceName) ? defaultServiceName : options.ServiceName!;
        cfg.WriteTo.OpenTelemetry(
            otlp =>
            {
                otlp.Endpoint = endpoint.ToString();
                otlp.Protocol = OtlpProtocol.Grpc;
                otlp.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = serviceName };
                otlp.RestrictedToMinimumLevel = minimumLevel;
            },
            ignoreEnvironment: true);
    }
}
