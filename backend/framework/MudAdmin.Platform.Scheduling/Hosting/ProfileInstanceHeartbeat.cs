using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 合并执行端的心跳：按切片显式携带自己的 <see cref="MudAdmin.SharedKernel.Options.SchedulingOptions"/>（InstanceId / 心跳间隔）与角色，
/// 使一个进程能分别以 worker / ai-worker 两个角色各注册一条心跳（Redis 注册表下运维页可分别判断两个切片存活）。
/// </summary>
internal sealed partial class ProfileInstanceHeartbeat(
    IInstanceRegistry registry,
    MudAdmin.SharedKernel.Options.SchedulingOptions scheduling,
    string role,
    ILogger<ProfileInstanceHeartbeat> logger) : InstanceHeartbeatLoop(registry)
{
    protected override string InstanceId => scheduling.InstanceId;

    protected override string Role => role;

    protected override TimeSpan Interval => TimeSpan.FromSeconds(Math.Max(10, scheduling.InstanceHeartbeatSeconds));

    protected override void LogRegistered(string instanceId, string roleName, double intervalSeconds)
        => Log.LogRegistered(logger, instanceId, roleName, intervalSeconds);

    protected override void LogHeartbeatFailed(Exception exception, string instanceId)
        => Log.LogHeartbeatFailed(logger, exception, instanceId);

    protected override void LogUnregistered(string instanceId) => Log.LogUnregistered(logger, instanceId);

    protected override void LogUnregisterFailed(Exception exception, string instanceId)
        => Log.LogUnregisterFailed(logger, exception, instanceId);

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
