using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 调度实例心跳循环唯一实现：启动注册 → 周期续约 → 退出注销，异常不阻断宿主。
/// <para>
/// 单执行端与合并执行端（按切片各注册一条）只提供标识/角色/间隔与日志文案；
/// 日志仍由子类各自的 <c>[LoggerMessage]</c> 输出，保持既有 category 与检索口径不变。
/// </para>
/// </summary>
internal abstract class InstanceHeartbeatLoop(IInstanceRegistry registry) : BackgroundService
{
    protected abstract string InstanceId { get; }

    protected abstract string Role { get; }

    protected abstract TimeSpan Interval { get; }

    protected abstract void LogRegistered(string instanceId, string role, double intervalSeconds);

    protected abstract void LogHeartbeatFailed(Exception exception, string instanceId);

    protected abstract void LogUnregistered(string instanceId);

    protected abstract void LogUnregisterFailed(Exception exception, string instanceId);

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var instanceId = InstanceId;
        var role = Role;
        var interval = Interval;

        try
        {
            await registry.RegisterAsync(instanceId, role, stoppingToken);
            LogRegistered(instanceId, role, interval.TotalSeconds);

            using var timer = new PeriodicTimer(interval);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await registry.RegisterAsync(instanceId, role, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停机
        }
        catch (Exception ex)
        {
            // 心跳失败不阻断宿主（下一次 tick 重试；分片可能暂时少算自身）
            LogHeartbeatFailed(ex, instanceId);
        }
        finally
        {
            try
            {
                await registry.UnregisterAsync(instanceId, CancellationToken.None);
                LogUnregistered(instanceId);
            }
            catch (Exception ex)
            {
                LogUnregisterFailed(ex, instanceId);
            }
        }
    }
}
