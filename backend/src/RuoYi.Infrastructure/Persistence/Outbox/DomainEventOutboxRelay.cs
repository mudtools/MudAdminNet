using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
}
