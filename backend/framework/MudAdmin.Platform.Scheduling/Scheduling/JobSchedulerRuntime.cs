using System.Reflection;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// 一个「调度执行端切片」的描述（合并执行端专用）：
/// <paramref name="SectionName"/> 是承载该切片调度参数的配置节名（如 <c>Scheduling</c> / <c>SchedulingAi</c>），
/// <paramref name="ExecutorAssemblies"/> 是该切片专属的执行器程序集（用于构建全局注册表与切片归属判定）。
/// <para>
/// 其余调度参数（SchedulerName / TablePrefix / InstanceId / InstanceRole / Jobs）统一从对应配置节绑定，
/// 使同一进程内可以并存多套物理隔离的具名调度器（docs/需求说明-01-系统基础设施.md §9.5.3）。
/// 合并只是把「两个执行端」放进一个进程，「调度器拓扑」仍是两套——对管理端镜像/聚合/运维页零感知。
/// </para>
/// </summary>
public sealed record JobSchedulerRuntime(
    string SectionName,
    IReadOnlyList<Assembly> ExecutorAssemblies);

/// <summary>
/// 合并执行端的心跳：与 <see cref="SchedulingInstanceHeartbeat"/> 同义，但按切片显式携带自己的
/// <see cref="SchedulingOptions"/>（InstanceId / 心跳间隔）与角色，使一个进程能分别以 worker / ai-worker
/// 两个角色各注册一条心跳（Redis 注册表下运维页可分别判断两个切片存活）。
/// </summary>
internal sealed partial class ProfileInstanceHeartbeat(
    IInstanceRegistry registry,
    SchedulingOptions scheduling,
    string role,
    ILogger<ProfileInstanceHeartbeat> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var instanceId = scheduling.InstanceId;
        var interval = TimeSpan.FromSeconds(Math.Max(10, scheduling.InstanceHeartbeatSeconds));

        try
        {
            await registry.RegisterAsync(instanceId, role, stoppingToken);
            Log.LogRegistered(logger, instanceId, role, interval.TotalSeconds);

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
            Log.LogHeartbeatFailed(logger, ex, instanceId);
        }
        finally
        {
            try
            {
                await registry.UnregisterAsync(instanceId, CancellationToken.None);
                Log.LogUnregistered(logger, instanceId);
            }
            catch (Exception ex)
            {
                Log.LogUnregisterFailed(logger, ex, instanceId);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "切片实例已注册：{InstanceId}（角色 {Role}，心跳 {Interval}s）")]
        public static partial void LogRegistered(ILogger logger, string instanceId, string role, double interval);

        [LoggerMessage(Level = LogLevel.Warning, Message = "切片实例心跳异常：{InstanceId}")]
        public static partial void LogHeartbeatFailed(ILogger logger, Exception exception, string instanceId);

        [LoggerMessage(Level = LogLevel.Information, Message = "切片实例已注销：{InstanceId}")]
        public static partial void LogUnregistered(ILogger logger, string instanceId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "切片实例注销失败：{InstanceId}")]
        public static partial void LogUnregisterFailed(ILogger logger, Exception exception, string instanceId);
    }
}