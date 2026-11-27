using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using MudAdmin.Caching.Redis;
using MudAdmin.Infrastructure.Configuration;
using MudAdmin.Persistence.FreeSql.Persistence;

namespace MudAdmin.Infrastructure.Install;

/// <summary>运行期配置热加载结果（失败只降级为"需重启"，不抛异常打断安装）。</summary>
/// <param name="ConfigurationReloaded">配置源已重新读盘</param>
/// <param name="DatabaseReady">当前进程可直接使用新配置的数据库连接</param>
/// <param name="CacheReady">当前进程已切换到新配置的缓存连接</param>
/// <param name="Failure">首个失败环节的中文原因（null 表示全部成功）</param>
public sealed record RuntimeReloadResult(bool ConfigurationReloaded, bool DatabaseReady, bool CacheReady,
    string? Failure)
{
    /// <summary>是否全部成功（失败时安装向导仍标记为已安装，只把 RequiresRestart 置 true）</summary>
    public bool Success => Failure is null;
}

/// <summary>运行期配置热加载端口（安装向导写入配置文件后调用）。</summary>
public interface IRuntimeConfigurationReloader
{
    /// <summary>按顺序重载配置源 → 数据库连接 → 缓存连接；任一步失败即返回失败原因，不抛异常。</summary>
    Task<RuntimeReloadResult> ReloadAsync(CancellationToken ct = default);
}

/// <summary>
/// 热加载编排（顺序不可颠倒）：
/// 1) 配置源重新读盘——后续两步都靠 <see cref="Microsoft.Extensions.Options.IOptionsMonitor{T}"/> 的当前值；
/// 2) FreeSql 句柄确认新配置可用（尚未构建实例 → 下次解析即新连接；已按旧连接构建 → 需重启）；
/// 3) Redis 连接替换并驱动订阅重连。
/// 都不重建 DI 容器：容器内的 Scoped 实例在下一个请求作用域自然拿到新连接。
/// </summary>
public sealed partial class RuntimeConfigurationReloader(
    IConfiguration configuration,
    IServiceProvider services,
    ILogger<RuntimeConfigurationReloader> logger) : IRuntimeConfigurationReloader
{
    /// <inheritdoc />
    public async Task<RuntimeReloadResult> ReloadAsync(CancellationToken ct = default)
    {
        if (!configuration.TryReload(out var error))
        {
            Log.LogWarning1(logger, error);
            return new RuntimeReloadResult(false, false, false, "配置文件重新加载失败");
        }

        var database = false;
        if (services.GetService<FreeSqlHandle>() is { } handle)
        {
            try
            {
                switch (handle.Reload())
                {
                    case FreeSqlReloadResult.Applied:
                        database = true;
                        break;
                    case FreeSqlReloadResult.NotConfigured:
                        return new RuntimeReloadResult(true, false, false, "尚未配置数据库连接");
                    default:
                        return new RuntimeReloadResult(true, false, false, "数据库连接已按旧配置建立，需重启服务");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning2(logger, ex);
                return new RuntimeReloadResult(true, false, false, "数据库连接自检失败");
            }
        }

        var redis = false;
        if (services.GetService<IRedisConnectionReloader>() is { } reloader)
        {
            try
            {
                redis = await reloader.ReloadAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning3(logger, ex);
                return new RuntimeReloadResult(true, database, false, "缓存连接重建失败");
            }

            if (!redis)
            {
                return new RuntimeReloadResult(true, database, false, "缓存连接重建失败");
            }
        }

        return new RuntimeReloadResult(true, database, redis, null);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "运行配置重新加载失败，安装完成后需要重启服务")]
        public static partial void LogWarning1(ILogger logger, Exception? exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "运行期数据库连接重建失败，安装完成后需要重启服务")]
        public static partial void LogWarning2(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "运行期缓存连接重建失败，安装完成后需要重启服务")]
        public static partial void LogWarning3(ILogger logger, Exception exception);
    }
}
