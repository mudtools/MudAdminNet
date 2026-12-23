using System.Globalization;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Serilog;
using Serilog.Events;

namespace MudAdmin.Hosting.Observability;

/// <summary>
/// Serilog 宿主装配（四宿主共用）：先清空 MEL 默认 provider，再注册 Console + 主文件 + 独立 error 文件三 sink；
/// 级别经 <see cref="LoggingLevelBridge"/> 从 <c>Logging:LogLevel</c> 映射，并统一附加 <see cref="TraceIdEnricher"/>。
/// 文件前缀由宿主传入（api / worker / aiworker / worker-merged），文件按天与单卷 100MB 双滚动、按 30 天保留。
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
            LoggingLevelBridge.Apply(cfg, services.GetRequiredService<IConfiguration>());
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
        });

        return builder;
    }
}
