using Microsoft.Extensions.Configuration;

using Serilog;
using Serilog.Events;

namespace MudAdmin.Infrastructure.Observability;

/// <summary>
/// 把 MEL 的 <c>Logging:LogLevel</c> 映射成 Serilog 最低级别（两宿主共用，避免各写一份漂移）。
/// Serilog 装配会以 <c>SerilogLoggerFactory</c> 顶替 <c>ILoggerFactory</c> 且不读取 MEL 的过滤配置，
/// 因此宿主 appsettings 里的 <c>Microsoft.AspNetCore=Warning</c> / <c>Quartz=Warning</c> 不会自动生效：
/// 不显式桥接时，框架级 Information（每个请求的 Request starting/Executing endpoint、
/// 预期内的 JWT 过期堆栈）会全部落盘并淹没真正的错误。
/// </summary>
public static class LoggingLevelBridge
{
    /// <summary>
    /// 按 <c>Logging:LogLevel</c> 设置默认级别与分类覆盖（键与 MEL 完全一致，不引入第二套配置）。
    /// 该节缺失或取值非法时保持 Serilog 默认行为（Information）。
    /// </summary>
    public static void Apply(LoggerConfiguration logger, IConfiguration configuration)
    {
        var levels = configuration.GetSection("Logging:LogLevel").Get<Dictionary<string, string>>();
        if (levels is null || levels.Count == 0)
        {
            return;
        }

        logger.MinimumLevel.Is(TryParse(levels.GetValueOrDefault("Default"), out var defaultLevel)
            ? defaultLevel
            : LogEventLevel.Information);

        foreach (var (category, value) in levels)
        {
            if (string.Equals(category, "Default", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TryParse(value, out var level))
            {
                logger.MinimumLevel.Override(category, level);
            }
        }
    }

    private static bool TryParse(string? value, out LogEventLevel level)
        => Enum.TryParse(value, ignoreCase: true, out level);
}
