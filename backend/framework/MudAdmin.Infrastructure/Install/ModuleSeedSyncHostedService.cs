using FreeSql;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Infrastructure.Install;

/// <summary>
/// 启动自动补种（Seeds:AutoSync，默认开启）：
/// 已安装实例启动后按当前程序集清单补缺核心/模块种子，并同步 sys_module_seed。
/// 数据库不可用或尚未安装时只记录日志，不影响服务启动。
/// </summary>
public sealed partial class ModuleSeedSyncHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<SeedsOptions> seedsOptions,
    IOptions<FreeSqlOptions> freeSqlOptions,
    ILogger<ModuleSeedSyncHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var seeds = seedsOptions.Value;
        if (!seeds.AutoSync)
        {
            Log.LogInformation1(logger);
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
            if (string.IsNullOrWhiteSpace(freeSqlOptions.Value.ConnectionString))
            {
                Log.LogInformation2(logger);
                return;
            }

            using var scope = scopeFactory.CreateScope();
            var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
            var installed = await fsql.Select<SysConfig>()
                .Where(config => config.ConfigKey == InstallSeedData.InstallTimeKey)
                .AnyAsync(stoppingToken);
            if (!installed)
            {
                Log.LogInformation3(logger);
                return;
            }

            try
            {
                var changedClientIds = await BuiltInClientAccessPathSynchronizer.SyncAsync(fsql, stoppingToken);
                var cacheInvalidator = scope.ServiceProvider.GetRequiredService<IClientPolicyCacheInvalidator>();
                foreach (var clientId in changedClientIds)
                {
                    try
                    {
                        await cacheInvalidator.InvalidateAsync(clientId, stoppingToken);
                    }
                    catch (Exception ex)
                    {
                        Log.LogWarning8(logger, ex, clientId);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.LogWarning7(logger, ex);
            }

            var synchronizer = scope.ServiceProvider.GetRequiredService<ModuleSeedSynchronizer>();
            // 业务唯一索引幂等安装（W5/B6）：与种子补种同时机，先建索引再补数据
            await UniqueIndexInstaller.InstallAsync(fsql, logger, stoppingToken);
            var result = await synchronizer.SyncAsync(fsql,
                new ModuleSeedSyncOptions("startup", seeds.DisableOrphanedMenus), stoppingToken);
            if (result.Errors.Count > 0)
            {
                Log.LogWarning4(logger, string.Join("；", result.Errors));
            }

            try
            {
                fsql.CodeFirst.SyncStructure<SysAiPrompt>();
                fsql.CodeFirst.SyncStructure<SysAiAgent>();
                fsql.CodeFirst.SyncStructure<SysAiAgentVersion>();
                await scope.ServiceProvider.GetRequiredService<IAiAgentKnowledgeStore>()
                    .EnsureSchemaAsync(stoppingToken);

                var aiSeeds = scope.ServiceProvider.GetRequiredService<AiAssetSeedBundle>();
                await scope.ServiceProvider.GetRequiredService<AiAssetSeedService>()
                    .SyncAsync(aiSeeds, stoppingToken);
            }
            catch (Exception ex)
            {
                Log.LogWarning6(logger, ex);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // 启动期数据库可能尚未就绪：记录后继续运行，不阻断服务
            Log.LogWarning5(logger, ex);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "模块种子自动补种已关闭（Seeds:AutoSync=false）")]
        public static partial void LogInformation1(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "尚未配置数据库连接（首次安装前），跳过模块种子自动补种")]
        public static partial void LogInformation2(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "数据库尚未完成安装，跳过模块种子自动补种")]
        public static partial void LogInformation3(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "模块种子自动补种完成但存在错误：{Errors}")]
        public static partial void LogWarning4(ILogger logger, string errors);

        [LoggerMessage(Level = LogLevel.Warning, Message = "模块种子自动补种失败，本次启动跳过（可稍后在管理端手工同步）")]
        public static partial void LogWarning5(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 内置资产补种失败，本次启动跳过（可稍后手工同步）")]
        public static partial void LogWarning6(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "内置客户端访问路径补种失败，本次启动跳过")]
        public static partial void LogWarning7(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "内置客户端 {ClientId} 策略缓存失效失败，等待缓存自然过期")]
        public static partial void LogWarning8(ILogger logger, Exception exception, string clientId);
    }
}
