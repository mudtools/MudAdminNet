using FreeSql;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Domain.System;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// 触发审计监听器（observability-remediation-plan J4）：misfire 发生时记 Warning 并落一条
/// sys_job_log（status=1，job_message="misfire 补偿"），让错过触发有痕迹。
/// 执行成功/失败日志由 MudAdminJob 承担，此处不重复记录（misfire 补跑会产生"标记 + 执行结果"两条，语义可区分）。
/// 监听器随调度器单例存活，经 IServiceScopeFactory 创建 scope 解析 Scoped IFreeSql。
/// Quartz 4.x ITriggerListener 全成员带默认实现，此处只关心 misfire。
/// </summary>
public sealed partial class JobAuditTriggerListener(
    IServiceScopeFactory scopeFactory,
    ILogger<JobAuditTriggerListener> logger) : ITriggerListener
{
    public string Name => "jobAudit";

    public async ValueTask TriggerMisfired(ITrigger trigger, IScheduler scheduler, CancellationToken cancellationToken = default)
    {
        Log.LogWarning1(logger, trigger.Key, trigger.JobKey, trigger.NextFireTimeUtc);

        try
        {
            using var scope = scopeFactory.CreateScope();
            var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
            var now = DateTime.UtcNow;
            await fsql.Insert(new SysJobLog
            {
                JobName = trigger.JobKey.Name,
                JobGroup = trigger.JobKey.Group,
                ExecutorName = trigger.JobDataMap.GetString(MudAdminJob.ExecutorNameKey) ?? trigger.JobKey.Name,
                Status = "1",
                LogType = JobLogTypes.Misfire,
                JobMessage = "misfire 补偿",
                StartTime = now,
                StopTime = now,
                CostTime = 0
            }).ExecuteAffrowsAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            Log.LogError2(logger, ex, trigger.Key);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "触发器 misfire：{Trigger}（job={Job}，计划触发 {FireTime}）")]
        public static partial void LogWarning1(ILogger logger, Quartz.TriggerKey trigger, Quartz.JobKey job, DateTimeOffset? fireTime);

        [LoggerMessage(Level = LogLevel.Error, Message = "misfire 落痕失败（不影响调度）：{Trigger}")]
        public static partial void LogError2(ILogger logger, Exception exception, Quartz.TriggerKey trigger);

    }
}