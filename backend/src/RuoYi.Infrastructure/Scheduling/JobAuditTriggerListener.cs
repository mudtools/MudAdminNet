using FreeSql;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Scheduling;

/// <summary>
/// 触发审计监听器（observability-remediation-plan J4）：misfire 发生时记 Warning 并落一条
/// sys_job_log（status=1，job_message="misfire 补偿"），让错过触发有痕迹。
/// 执行成功/失败日志由 RuoYiJob 承担，此处不重复记录（misfire 补跑会产生"标记 + 执行结果"两条，语义可区分）。
/// 监听器随调度器单例存活，经 IServiceScopeFactory 创建 scope 解析 Scoped IFreeSql。
/// Quartz 4.x ITriggerListener 全成员带默认实现，此处只关心 misfire。
/// </summary>
public sealed class JobAuditTriggerListener(
    IServiceScopeFactory scopeFactory,
    ILogger<JobAuditTriggerListener> logger) : ITriggerListener
{
    public string Name => "jobAudit";

    public async ValueTask TriggerMisfired(ITrigger trigger, IScheduler scheduler, CancellationToken cancellationToken = default)
    {
        logger.LogWarning("触发器 misfire：{Trigger}（job={Job}，计划触发 {FireTime}）",
            trigger.Key, trigger.JobKey, trigger.NextFireTimeUtc);

        try
        {
            using var scope = scopeFactory.CreateScope();
            var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
            var now = DateTime.UtcNow;
            await fsql.Insert(new SysJobLog
            {
                JobName = trigger.JobKey.Name,
                JobGroup = trigger.JobKey.Group,
                ExecutorName = trigger.JobDataMap.GetString(RuoYiJob.ExecutorNameKey) ?? trigger.JobKey.Name,
                Status = "1",
                JobMessage = "misfire 补偿",
                StartTime = now,
                StopTime = now,
                CostTime = 0
            }).ExecuteAffrowsAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "misfire 落痕失败（不影响调度）：{Trigger}", trigger.Key);
        }
    }
}