using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Caching;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// 模型清单广播订阅（docs/ai-config-remediation-plan.md §8.1 / N3）：
/// 收到其它节点的 <see cref="AiModelRegistry.ChangedChannel"/> 消息后只清本地快照。
/// <para>
/// 必须容错：<c>RedisPubSub</c> 是懒连接，Redis 未配置（首次安装/单机无缓存）时订阅会抛异常，
/// 此时仅打日志并退回"TTL 60 秒自然收敛"，绝不能让宿主启动失败。
/// </para>
/// </summary>
public sealed partial class AiModelInvalidationService(
    AiModelRegistry registry,
    IPubSubBus bus,
    ILogger<AiModelInvalidationService> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // 订阅放在后台：不得阻塞启动，也不得因 Redis 不可用拖垮宿主
        _ = Task.Run(async () =>
        {
            try
            {
                await bus.SubscribeAsync(AiModelRegistry.ChangedChannel, (_, _) =>
                {
                    registry.InvalidateLocal();
                    return Task.CompletedTask;
                }, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Log.LogSubscriptionFailed(logger, ex);
            }
        }, CancellationToken.None);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;


    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型变更订阅失败：跨实例失效退化为快照 TTL 收敛（功能不受影响）")]
        public static partial void LogSubscriptionFailed(ILogger logger, Exception exception);
    }
}
