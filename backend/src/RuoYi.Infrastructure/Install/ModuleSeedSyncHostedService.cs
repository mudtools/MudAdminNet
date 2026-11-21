using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Install;

/// <summary>
/// 启动自动补种（Seeds:AutoSync，默认开启）：
/// 已安装实例启动后按当前程序集清单补缺核心/模块种子，并同步 sys_module_seed。
/// 数据库不可用或尚未安装时只记录日志，不影响服务启动。
/// </summary>
public sealed class ModuleSeedSyncHostedService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ModuleSeedSyncHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Seeds:AutoSync", true))
        {
            logger.LogInformation("模块种子自动补种已关闭（Seeds:AutoSync=false）");
            return;
        }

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
            // 首次安装前部署配置里没有连接串：直接跳过，避免解析 IFreeSql 抛"masterConnectionString 不可为空"
            // 把异常堆栈写进启动日志。安装向导完成并重启后自动生效（与 DomainEventOutboxRelay 判定口径一致）。
            if (string.IsNullOrWhiteSpace(configuration["FreeSql:ConnectionString"]))
            {
                logger.LogInformation("尚未配置数据库连接（首次安装前），跳过模块种子自动补种");
                return;
            }

            using var scope = scopeFactory.CreateScope();
            var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
            var installed = await fsql.Select<SysConfig>()
                .Where(config => config.ConfigKey == InstallSeedData.InstallTimeKey)
                .AnyAsync(stoppingToken);
            if (!installed)
            {
                logger.LogInformation("数据库尚未完成安装，跳过模块种子自动补种");
                return;
            }

            var synchronizer = scope.ServiceProvider.GetRequiredService<ModuleSeedSynchronizer>();
            // 业务唯一索引幂等安装（W5/B6）：与种子补种同时机，先建索引再补数据
            await UniqueIndexInstaller.InstallAsync(fsql, logger, stoppingToken);
            var disableOrphanedMenus = configuration.GetValue("Seeds:DisableOrphanedMenus", true);
            var result = await synchronizer.SyncAsync(fsql,
                new ModuleSeedSyncOptions("startup", disableOrphanedMenus), stoppingToken);
            if (result.Errors.Count > 0)
            {
                logger.LogWarning("模块种子自动补种完成但存在错误：{Errors}", string.Join("；", result.Errors));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // 启动期数据库可能尚未就绪：记录后继续运行，不阻断服务
            logger.LogWarning(ex, "模块种子自动补种失败，本次启动跳过（可稍后在管理端手工同步）");
        }
    }
}
