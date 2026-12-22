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
/// 文件前缀由宿主传入（api / worker / aiworker / worker-merged），保留期与滚动策略固定为按天、30 天。
/// </summary>
public static class SerilogHostingExtensions
{
    /// <summary>按宿主前缀装配 Serilog 日志管道，返回同一 builder 以便链式调用。</summary>
    public static IHostApplicationBuilder AddMudAdminSerilogLogging(this IHostApplicationBuilder builder,
        string filePrefix)
    {
        builder.Logging.ClearProviders();
        builder.Services.AddSerilog((services, cfg) =>
        {
            LoggingLevelBridge.Apply(cfg, services.GetRequiredService<IConfiguration>());
            cfg.Enrich.FromLogContext()
                .Enrich.With<TraceIdEnricher>()
                .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
                .WriteTo.File($"logs/{filePrefix}-.log", formatProvider: CultureInfo.InvariantCulture,
                    rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
                .WriteTo.File($"logs/{filePrefix}-error-.log",
                    restrictedToMinimumLevel: LogEventLevel.Error,
                    formatProvider: CultureInfo.InvariantCulture,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 30);
        });

        return builder;
    }
}
