using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;

namespace MudAdmin.Persistence.FreeSql.Persistence.Outbox;

/// <summary>
/// 发件箱中继（docs/需求说明-01-系统基础设施.md Outbox 章）：
/// 每轮创建独立 DI 作用域，分别解析派发器与清理器：派发是在线路径，清理是低频后台保留期路径。
/// 多实例同时运行由派发器的行级租约抢占保证不重复处理。
/// </summary>
public sealed partial class DomainEventOutboxRelay(
    IServiceScopeFactory scopeFactory,
    IOptions<DomainEventOutboxOptions> options,
    ILogger<DomainEventOutboxRelay> logger) : BackgroundService
{
    private long _nextCleanupMs;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.RelayEnabled)
        {
            // 中继关闭时无轮询者刷新积压指标，显式归零避免监控看到陈旧值
            MudAdmin.SharedKernel.Diagnostics.AggregateEventMetrics.OnOutboxPending(0);
            Log.LogInformation1(logger);
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, settings.PollIntervalSeconds)));
        try
        {
            do
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();

                    // 数据库未配置或尚未完成安装：跳过本轮，避免 CodeFirst 在安装向导执行前自动建表，
                    // 导致安装校验误判“目标数据库已存在数据表”而阻断首次安装
                    if (!await IsDatabaseReadyAsync(scope.ServiceProvider, stoppingToken))
                    {
                        continue;
                    }

                    var dispatcher = scope.ServiceProvider.GetRequiredService<OutboxDispatcher>();

                    // 先派发再清理：清理为低频批处理，不应阻塞本轮事件投递
                    await dispatcher.DispatchPendingAsync(stoppingToken);

                    var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    if (now >= _nextCleanupMs)
                    {
                        _nextCleanupMs = now + Math.Max(1, settings.CleanupIntervalMinutes) * 60_000L;
                        try
                        {
                            var cleaner = scope.ServiceProvider.GetRequiredService<OutboxCleaner>();
                            await cleaner.CleanupAsync(stoppingToken);
                        }
                        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            Log.LogError2(logger, ex);
                        }
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Log.LogError3(logger, ex);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 宿主停止：正常退出
        }
    }

    /// <summary>
    /// 是否可以访问数据库：未配置连接串（首次安装前）或未完成安装时均跳过本轮。
    /// 仅 Api 宿主注册安装状态；JobWorker 等宿主未注册时只校验连接串（保持原有行为）。
    /// </summary>
    internal static async Task<bool> IsDatabaseReadyAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var configuration = services.GetService<IConfiguration>();
        if (string.IsNullOrWhiteSpace(configuration?["FreeSql:ConnectionString"]))
        {
            return false;
        }

        var handle = services.GetService<FreeSqlHandle>();
        if (handle is not null && handle.Reload(log: false) is FreeSqlReloadResult.NotConfigured or FreeSqlReloadResult.RestartRequired)
        {
            // 配置文件可能已指向新库，但进程仍持有旧实例；此时派发或清理都会写错目标库。
            return false;
        }

        var reader = services.GetService<IInstallStateReader>();
        if (reader is null)
        {
            return true;
        }

        return await reader.IsInstalledAsync(cancellationToken);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "发件箱中继未启用（Outbox:RelayEnabled=false）")]
        public static partial void LogInformation1(ILogger logger);

        [LoggerMessage(Level = LogLevel.Error, Message = "发件箱清理失败，等待下一周期")]
        public static partial void LogError2(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "发件箱中继轮询失败，等待下一轮")]
        public static partial void LogError3(ILogger logger, Exception exception);

    }
}
