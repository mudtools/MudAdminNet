using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Application.AI.Ports;
namespace MudAdmin.Seeding;

/// <summary>
/// 启动期数据同步（唯一实现，供两种时机共用）：
/// <list type="bullet">
/// <item>宿主启动：<see cref="ModuleSeedSyncHostedService"/> 延迟若干秒后调用一次；</item>
/// <item>安装完成：安装向导写入配置并热加载后立即调用（此时进程从未正常启动过，HostedService 已提前退出）。</item>
/// </list>
/// 全程幂等：内置客户端访问路径、业务唯一索引、模块种子、AI 内置资产都按"缺则补"语义执行；
/// 进程内闸门保证两个时机不会并发跑同一份同步（并发会与 DDL/唯一索引争锁）。
/// 数据库未配置或尚未完成安装时返回 false，只记日志，不影响宿主启动；
/// 唯一例外是幂等回执唯一索引安装失败（<see cref="UniqueIndexInstaller.CriticalUniqueIndexInstallException"/>），此时必须中止启动。
/// </summary>
public sealed partial class StartupDataSynchronizer(
    IServiceScopeFactory scopeFactory,
    IOptions<SeedsOptions> seedsOptions,
    IOptionsMonitor<FreeSqlOptions> freeSqlOptions,
    AiAssetSeedBundle aiAssetSeeds,
    ILogger<StartupDataSynchronizer> logger) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;

    /// <summary>按 Seeds 配置执行同步（宿主启动路径）。</summary>
    public Task<bool> SyncAsync(string trigger, CancellationToken ct)
        => SyncAsync(trigger, seedsOptions.Value.DisableOrphanedMenus, requireInstalled: true, ct);

    /// <summary>执行同步；返回 false 表示未执行或执行过程中存在失败。</summary>
    public async Task<bool> SyncAsync(string trigger, bool disableOrphanedMenus, CancellationToken ct)
        => await SyncAsync(trigger, disableOrphanedMenus, requireInstalled: true, ct);

    /// <summary>安装完成前的同步入口；此时安装标记尚未写入，由安装状态机保证目标库正确。</summary>
    internal async Task<bool> SyncAsync(string trigger, bool disableOrphanedMenus, bool requireInstalled,
        CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return await SyncCoreAsync(trigger, disableOrphanedMenus, requireInstalled, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException
                                     and not UniqueIndexInstaller.CriticalUniqueIndexInstallException)
        {
            Log.LogWarning10(logger, ex);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>释放进程内闸门；作用域与仓储由 DI 单独释放。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _gate.Dispose();
        }
    }

    private async Task<bool> SyncCoreAsync(string trigger, bool disableOrphanedMenus, bool requireInstalled,
        CancellationToken ct)
    {
        // 首次安装前部署配置里没有连接串：直接跳过，避免解析 IFreeSql 抛"尚未配置数据库连接"
        // 把异常堆栈写进启动日志。安装完成后的热加载路径由安装向导直接调用本方法。
        // 读 CurrentValue 而非 Value：安装向导写入配置后要看到重载后的最新值。
        var currentFreeSqlOptions = freeSqlOptions.CurrentValue;
        if (string.IsNullOrWhiteSpace(currentFreeSqlOptions.ConnectionString))
        {
            Log.LogInformation2(logger);
            return false;
        }

        using var scope = scopeFactory.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        if (requireInstalled && !await fsql.Select<SysConfig>()
                .Where(config => config.ConfigKey == InstallSeedData.InstallTimeKey)
                .AnyAsync(ct))
        {
            Log.LogInformation3(logger);
            return false;
        }

        var success = true;
        if (currentFreeSqlOptions.AutoSyncStructure)
        {
            // 自动建表为惰性触发，唯一索引必须先于实体首次访问安装。
            fsql.CodeFirst.SyncStructure(fsql.ConfiguredTypes().ToArray());
        }

        // 既有业务唯一索引不依赖自动建表：表缺失时单条索引失败只记日志，不阻断启动与种子补种；
        // 但幂等回执索引（办理/发起）缺失会让同键并发失去兜底，必须抛错拒绝启动。
        try
        {
            await UniqueIndexInstaller.InstallAsync(fsql, logger, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException
                                     and not UniqueIndexInstaller.CriticalUniqueIndexInstallException)
        {
            success = false;
            Log.LogWarning9(logger, ex);
        }

        // 系统内置业务编码规则先于模块种子补齐：知识库/文档新增命令会直接取号，规则缺失会拒绝写入。
        try
        {
            var repaired = await SystemBillRuleSynchronizer.SyncAsync(fsql,
                scope.ServiceProvider.GetRequiredService<IIdGenerator>(),
                scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime, ct);
            if (repaired > 0)
            {
                Log.LogInformation11(logger, repaired);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            success = false;
            Log.LogWarning11(logger, ex);
        }

        try
        {
            var changedClientIds = new List<string>(
                await BuiltInClientAccessPathSynchronizer.SyncAsync(fsql, ct));
            changedClientIds.AddRange(
                await BuiltInClientAccessPathSynchronizer.CorrectLegacyActiveTimeoutsAsync(fsql, ct));
            var cacheInvalidator = scope.ServiceProvider.GetRequiredService<IClientPolicyCacheInvalidator>();
            foreach (var clientId in changedClientIds)
            {
                try
                {
                    await cacheInvalidator.InvalidateAsync(clientId, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    success = false;
                    Log.LogWarning8(logger, ex, clientId);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            success = false;
            Log.LogWarning7(logger, ex);
        }

        if (seedsOptions.Value.AutoSync)
        {
            var synchronizer = scope.ServiceProvider.GetRequiredService<ModuleSeedSynchronizer>();
            var result = await synchronizer.SyncAsync(fsql,
                new ModuleSeedSyncOptions(trigger, disableOrphanedMenus), ct);
            if (result.Errors.Count > 0)
            {
                success = false;
                Log.LogWarning4(logger, string.Join("；", result.Errors));
            }

            if (result.DictTypeInserted > 0 || result.DictDataInserted > 0)
            {
                await InvalidateDictCacheAsync(scope.ServiceProvider, ct);
            }
        }
        else
        {
            Log.LogInformation1(logger);
        }

        try
        {
            // AI 资产表：AutoSyncStructure 关闭的部署仍需显式建表（安装向导的 Schema 步骤只覆盖
            // 实例映射快照 fsql.ConfiguredTypes()，此处是启动期兜底）
            fsql.CodeFirst.SyncStructure<SysAiPrompt>();
            fsql.CodeFirst.SyncStructure<SysAiPromptVersion>();
            fsql.CodeFirst.SyncStructure<SysAiAgent>();
            fsql.CodeFirst.SyncStructure<SysAiAgentVersion>();
            // 模型模板预设（AutoSyncStructure 关闭的部署同样需要显式建表）
            fsql.CodeFirst.SyncStructure<SysAiProviderModelPreset>();
            await scope.ServiceProvider.GetRequiredService<IAiAgentKnowledgeStore>()
                .EnsureSchemaAsync(ct);

            await scope.ServiceProvider.GetRequiredService<AiAssetSeedService>()
                .SyncAsync(aiAssetSeeds, ct);

            fsql.CodeFirst.SyncStructure<SysAiMcpServer>();
            fsql.CodeFirst.SyncStructure<SysAiAgentMcpRef>();
            await scope.ServiceProvider.GetRequiredService<IAiAgentMcpStore>()
                .EnsureSchemaAsync(ct);
            // 子智能体引用关系（AutoSyncStructure 关闭的部署同样需要显式建表）
            await scope.ServiceProvider.GetRequiredService<IAiAgentSubAgentStore>()
                .EnsureSchemaAsync(ct);
            // 技能资产、版本快照与技能引用关系（AutoSyncStructure 关闭的部署同样需要显式建表）
            fsql.CodeFirst.SyncStructure<SysAiSkill>();
            fsql.CodeFirst.SyncStructure<SysAiSkillVersion>();
            await scope.ServiceProvider.GetRequiredService<IAiAgentSkillStore>()
                .EnsureSchemaAsync(ct);

            // 关键词全文索引（SQLite FTS5 / PostgreSQL pg_trgm）：与种子补种同时机创建，失败只告警；
            // 查询侧会回退 LIKE，因此这里不把失败计入同步结果。
            var searchIndexInitializer = scope.ServiceProvider.GetService<IAiKnowledgeSearchIndexInitializer>();
            if (searchIndexInitializer is not null)
            {
                await searchIndexInitializer.EnsureAsync(ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            success = false;
            Log.LogWarning6(logger, ex);
        }

        return success;
    }

    /// <summary>补种字典后清掉可能已缓存的空结果，避免前端继续读到旧字典。</summary>
    private async Task InvalidateDictCacheAsync(IServiceProvider services, CancellationToken ct)
    {
        var cache = services.GetService<ICacheStore>();
        if (cache is null)
        {
            return;
        }

        try
        {
            await cache.RemoveByPatternAsync(CacheConstants.SysDictKey + "*", ct);
            await cache.RemoveByPatternAsync(CacheConstants.SysDictTypeKey + "*", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning12(logger, ex);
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

        [LoggerMessage(Level = LogLevel.Warning, Message = "业务唯一索引安装失败，本次同步未完成")]
        public static partial void LogWarning9(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 内置资产补种失败，本次跳过（可稍后手工同步）")]
        public static partial void LogWarning6(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "内置客户端访问路径补种失败，本次跳过")]
        public static partial void LogWarning7(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "内置客户端 {ClientId} 策略缓存失效失败，等待缓存自然过期")]
        public static partial void LogWarning8(ILogger logger, Exception exception, string clientId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "启动期数据同步执行失败")]
        public static partial void LogWarning10(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "系统内置编号规则补齐完成，共修复 {Count} 项")]
        public static partial void LogInformation11(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "系统内置编号规则补齐失败，知识库/文档新增可能因规则缺失而拒绝")]
        public static partial void LogWarning11(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "字典补种后清理字典缓存失败，旧空结果可能残留")]
        public static partial void LogWarning12(ILogger logger, Exception exception);
    }
}
