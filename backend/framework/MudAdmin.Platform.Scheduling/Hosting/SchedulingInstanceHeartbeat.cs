using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 调度实例心跳（docs/需求说明-01-系统基础设施.md 静态分片）：启动即注册，之后按间隔续约，退出时注销。
/// 只有执行端（JobWorker，非 ManageOnly）且使用 Redis 注册表时才注册为托管服务。
/// </summary>
public sealed partial class SchedulingInstanceHeartbeat(
    IInstanceRegistry registry,
    IOptions<SchedulingOptions> options,
    ILogger<SchedulingInstanceHeartbeat> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var instanceId = options.Value.InstanceId;
        // 管理端固定 api；执行端用 InstanceRole 区分（JobWorker=worker / AiWorker=ai-worker），未配置回落 worker
        var role = options.Value.ManageOnly
            ? "api"
            : string.IsNullOrWhiteSpace(options.Value.InstanceRole) ? "worker" : options.Value.InstanceRole;
        var interval = TimeSpan.FromSeconds(Math.Max(10, options.Value.InstanceHeartbeatSeconds));

        try
        {
            await registry.RegisterAsync(instanceId, role, stoppingToken);
            Log.LogInformation1(logger, instanceId, interval.TotalSeconds);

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
            Log.LogWarning2(logger, ex, instanceId);
        }
        finally
        {
            try
            {
                await registry.UnregisterAsync(instanceId, CancellationToken.None);
                Log.LogInformation3(logger, instanceId);
            }
            catch (Exception ex)
            {
                Log.LogWarning4(logger, ex, instanceId);
            }
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "调度实例已注册：{InstanceId}（心跳 {Interval}s）")]
        public static partial void LogInformation1(ILogger logger, string instanceId, double interval);

        [LoggerMessage(Level = LogLevel.Warning, Message = "调度实例心跳异常：{InstanceId}")]
        public static partial void LogWarning2(ILogger logger, Exception exception, string instanceId);

        [LoggerMessage(Level = LogLevel.Information, Message = "调度实例已注销：{InstanceId}")]
        public static partial void LogInformation3(ILogger logger, string instanceId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "调度实例注销失败：{InstanceId}")]
        public static partial void LogWarning4(ILogger logger, Exception exception, string instanceId);

    }
}
