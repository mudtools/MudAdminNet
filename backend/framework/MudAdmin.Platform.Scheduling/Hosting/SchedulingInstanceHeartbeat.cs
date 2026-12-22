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
internal sealed partial class SchedulingInstanceHeartbeat(
    IInstanceRegistry registry,
    IOptions<MudAdmin.SharedKernel.Options.SchedulingOptions> options,
    ILogger<SchedulingInstanceHeartbeat> logger) : InstanceHeartbeatLoop(registry)
{
    // 管理端固定 api；执行端用 InstanceRole 区分（JobWorker=worker / AiWorker=ai-worker），未配置回落 worker
    protected override string InstanceId => options.Value.InstanceId;

    protected override string Role => options.Value.ManageOnly
        ? "api"
        : string.IsNullOrWhiteSpace(options.Value.InstanceRole) ? "worker" : options.Value.InstanceRole;

    protected override TimeSpan Interval => TimeSpan.FromSeconds(Math.Max(10, options.Value.InstanceHeartbeatSeconds));

    protected override void LogRegistered(string instanceId, string role, double intervalSeconds)
        => Log.LogInformation1(logger, instanceId, intervalSeconds);

    protected override void LogHeartbeatFailed(Exception exception, string instanceId)
        => Log.LogWarning2(logger, exception, instanceId);

    protected override void LogUnregistered(string instanceId) => Log.LogInformation3(logger, instanceId);

    protected override void LogUnregisterFailed(Exception exception, string instanceId)
        => Log.LogWarning4(logger, exception, instanceId);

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
