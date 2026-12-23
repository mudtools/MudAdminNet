using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MudAdmin.Seeding;

/// <summary>
/// 启动自动补种（Seeds:AutoSync，默认开启）：已安装实例启动后按当前程序集清单补缺核心/模块种子，
/// 并同步 sys_module_seed。数据库不可用或尚未安装时只记录日志，不影响服务启动。
/// 具体动作在 <see cref="StartupDataSynchronizer"/> 内（与安装完成后的热加载路径共用同一实现）。
/// </summary>
public sealed partial class ModuleSeedSyncHostedService(
    StartupDataSynchronizer synchronizer,
    ILogger<ModuleSeedSyncHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            await synchronizer.SyncAsync("startup", stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is not UniqueIndexInstaller.CriticalUniqueIndexInstallException)
        {
            // 启动期数据库可能尚未就绪：记录后继续运行，不阻断服务；
            // 但幂等回执唯一索引安装失败必须向上抛，由宿主停止服务（BackgroundServiceExceptionBehavior.StopHost）。
            Log.LogWarning1(logger, ex);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "模块种子自动补种失败，本次启动跳过（可稍后在管理端手工同步）")]
        public static partial void LogWarning1(ILogger logger, Exception exception);
    }
}
