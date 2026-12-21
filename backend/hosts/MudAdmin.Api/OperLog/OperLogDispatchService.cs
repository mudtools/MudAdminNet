using Mediator;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Api.OperLog;

/// <summary>
/// 操作日志后台派发：从队列取事件，在独立作用域解析 <see cref="IPublisher"/> 投递给消费者落库。
/// 全链路兜底：任何异常只记告警与指标，不拖垮宿主；停止时结束当前循环即退出。
/// </summary>
public sealed partial class OperLogDispatchService(
    IOperLogDispatcher queue,
    IServiceScopeFactory scopeFactory,
    ILogger<OperLogDispatchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            OperLogEvent entry;
            try
            {
                entry = await queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                // 独立作用域：消费者落库依赖 Scoped IFreeSql，脱离原请求作用域，避免随请求释放而丢失。
                await using var scope = scopeFactory.CreateAsyncScope();
                var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
                await publisher.Publish(entry, CancellationToken.None);
            }
            catch (Exception ex)
            {
                OperLogMetrics.OnPublishedFailed();
                Log.LogWarning1(logger, ex, entry.Title);
            }
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "操作日志后台落库失败（模块 {Title}），该条记录已丢弃")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string? title);
    }
}