using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Infrastructure.Install;
using RuoYi.Infrastructure.Persistence.UnitOfWork;

namespace RuoYi.Infrastructure.Persistence.Outbox;

/// <summary>
/// 发件箱中继（aggregate-event-registry-plan Outbox 章）：
/// 每轮创建独立 DI 作用域解析派发器，处理到期待派发行；异常只记日志，不退出宿主。
/// 多实例同时运行由派发器的行级租约抢占保证不重复处理。
/// </summary>
public sealed class DomainEventOutboxRelay(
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
            AggregateEventMetrics.OnOutboxPending(0);
            logger.LogInformation("发件箱中继未启用（Outbox:RelayEnabled=false）");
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

                    // 未完成安装前数据库尚未初始化：跳过本轮，避免 CodeFirst 在安装向导执行前自动建表，
                    // 导致安装校验误判“目标数据库已存在数据表”而阻断首次安装
                    if (!await IsInstalledAsync(scope.ServiceProvider, stoppingToken))
                    {
                        continue;
                    }

                    var dispatcher = scope.ServiceProvider.GetRequiredService<DomainEventOutboxDispatcher>();

                    // 先派发再清理：清理为低频批处理，不应阻塞本轮事件投递
                    await dispatcher.DispatchPendingAsync(stoppingToken);

                    var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    if (now >= _nextCleanupMs)
                    {
                        _nextCleanupMs = now + Math.Max(1, settings.CleanupIntervalMinutes) * 60_000L;
                        try
                        {
                            await dispatcher.CleanupAsync(stoppingToken);
                        }
                        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            logger.LogError(ex, "发件箱清理失败，等待下一周期");
                        }
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "发件箱中继轮询失败，等待下一轮");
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
    /// 是否已完成安装：仅 Api 宿主注册安装状态；JobWorker 等宿主未注册时按已完成处理（保持原有行为）。
    /// 状态文件尚未生成（安装向导初始化前）同样视为未完成，避免提前访问数据库。
    /// </summary>
    private static async Task<bool> IsInstalledAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var store = services.GetService<InstallStateStore>();
        if (store is null)
        {
            return true;
        }

        var state = await store.ReadAsync(cancellationToken);
        return state?.Status == InstallStatuses.Installed;
    }
}
