using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Ai.Runtime;

/// <summary>
/// Push 运行态维护（docs/需求说明-05-AI.md）：常驻回收超时未续租的 turn 运行行，
/// 进程掉线/崩溃后把残留的 planning/active/stopping 收敛回 idle，避免状态永久悬挂。
/// <para>
/// 与 <c>AiAgentRuntime</c> 的租约回收同范式：<c>ExecuteAsync</c> 循环 + 独立作用域 + 单轮异常不终止宿主。
/// 仅 <c>Ai:Push:Enabled=true</c> 时注册；回收口径全部在库侧 CAS 条件更新内，本服务只按周期触发。
/// </para>
/// </summary>
public sealed partial class AiPushTurnMaintenanceService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<AiOptions> options,
    ILogger<AiPushTurnMaintenanceService> logger) : BackgroundService
{
    /// <summary>单轮回收条数上限（与存储层单次回收上限同量级）。</summary>
    private const int MaxReclaimBatch = 32;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ReclaimOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // 单轮失败不影响常驻：下一轮继续
                Log.LogTickFailed(logger, ex);
            }

            try
            {
                await Task.Delay(ResolveInterval(), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>单轮回收：返回归位行数（供测试与诊断调用）。</summary>
    internal async Task<int> ReclaimOnceAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAiPushTurnStore>();
        var reclaimed = await store.ReclaimExpiredLeasesAsync(
            timeProvider.GetUtcNow().UtcDateTime, MaxReclaimBatch, ct).ConfigureAwait(false);
        if (reclaimed > 0)
        {
            Log.LogLeasesReclaimed(logger, reclaimed);
        }

        return reclaimed;
    }

    /// <summary>回收周期取租约的一半（最少 5 秒）：过期行最快在一个租约窗口内被归位。</summary>
    private TimeSpan ResolveInterval()
        => TimeSpan.FromSeconds(Math.Max(5, Math.Max(1, options.Value.Push.LeaseSeconds) / 2));

    /// <summary>本类型日志定义（[LoggerMessage] 源生成）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Push 运行态回收单轮失败（下轮继续）")]
        public static partial void LogTickFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "已回收 {Count} 条 Push 超时运行租约")]
        public static partial void LogLeasesReclaimed(ILogger logger, int count);
    }
}
