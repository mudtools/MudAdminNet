using System.Collections.Concurrent;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

namespace MudAdmin.Platform.Scheduling.Execution;

/// <summary>
/// 触发审计监听器（docs/需求说明-01-系统基础设施.md）：misfire 发生时记 Warning 并落一条
/// sys_job_log（status=1），让错过触发有痕迹；同时写入结构化原因码、进程内累计次数与最近时间（GAP-3），
/// 供 A7 直接读取，不再依赖自由文本匹配。
/// 执行成功/失败日志由 MudAdminJob 承担，此处不重复记录（misfire 补跑会产生"标记 + 执行结果"两条，语义可区分）。
/// 落痕统一走 <see cref="IJobLogWriter"/>（与执行终态日志同一出口），监听器随调度器单例存活，
/// 仅在 misfire 时创建 scope 解析该端口与 <see cref="TimeProvider"/>（不引入 IFreeSql/Domain 依赖）。
/// Quartz 4.x ITriggerListener 全成员带默认实现，此处只关心 misfire。
/// </summary>
public sealed partial class JobAuditTriggerListener(
    IServiceScopeFactory scopeFactory,
    ILogger<JobAuditTriggerListener> logger) : ITriggerListener
{
    /// <summary>本进程内各触发器的 misfire 累计次数（重启清零，仅用于留痕可读性）</summary>
    private static readonly ConcurrentDictionary<TriggerKey, long> MisfireCounts = new();

    /// <inheritdoc />
    public string Name => "jobAudit";

    /// <inheritdoc />
    public async ValueTask TriggerMisfired(ITrigger trigger, IScheduler scheduler, CancellationToken cancellationToken = default)
    {
        var reasonCode = await ResolveReasonCodeAsync(trigger, scheduler, cancellationToken);
        var count = MisfireCounts.AddOrUpdate(trigger.Key, 1, (_, current) => current + 1);
        var reasonLabel = DescribeReason(reasonCode);

        Log.LogWarning1(logger, trigger.Key, trigger.JobKey, trigger.NextFireTimeUtc, reasonLabel, count);

        try
        {
            using var scope = scopeFactory.CreateScope();
            var writer = scope.ServiceProvider.GetRequiredService<IJobLogWriter>();
            var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            await writer.WriteAsync(new JobLogEntry(
                JobName: trigger.JobKey.Name,
                JobGroup: trigger.JobKey.Group,
                ExecutorName: trigger.JobDataMap.GetString(MudAdminJob.ExecutorNameKey) ?? trigger.JobKey.Name,
                JobParams: null,
                Status: "1",
                Message: $"misfire 补偿（{reasonLabel}，本进程第 {count} 次）",
                ExceptionInfo: null,
                StartTimeUtc: now,
                StopTimeUtc: now,
                CostTimeMs: 0,
                LogType: "misfire",
                MisfireReasonCode: reasonCode,
                MisfireCount: checked((int)count),
                LastMisfireTime: now), cancellationToken);
        }
        catch (Exception ex)
        {
            Log.LogError2(logger, ex, trigger.Key);
        }
    }

    /// <summary>推导 misfire 结构化原因码：先判调度器未运行，再判同一任务是否仍在执行。</summary>
    internal static async Task<string> ResolveReasonCodeAsync(ITrigger trigger, IScheduler scheduler,
        CancellationToken cancellationToken)
    {
        if (scheduler.Status is SchedulerStatus.Created or SchedulerStatus.Standby
            or SchedulerStatus.ShuttingDown or SchedulerStatus.Shutdown)
        {
            return JobMisfireReasons.SchedulerNotRunning;
        }

        var executing = await scheduler.QueryFireInstances(new FireInstanceQuery
        {
            Job = trigger.JobKey,
            State = FireInstanceState.Executing
        }, cancellationToken);
        if (executing.Items.Count > 0)
        {
            return JobMisfireReasons.JobInExecution;
        }

        return JobMisfireReasons.Unknown;
    }

    /// <summary>原因码的中文说明（写入 job_message，避免 AI 端再做文本猜测）</summary>
    internal static string DescribeReason(string code) => code switch
    {
        JobMisfireReasons.SchedulerNotRunning => "调度器未运行（standby/关闭中），期间未触发",
        JobMisfireReasons.JobInExecution => "上次触发仍在执行，疑似线程池阻塞或任务卡住",
        _ => "原因未明，需结合执行端心跳与实例在线状态判断"
    };

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "触发器 misfire：{Trigger}（job={Job}，计划触发 {FireTime}，{Reason}，本进程第 {Count} 次）")]
        public static partial void LogWarning1(ILogger logger, Quartz.TriggerKey trigger, Quartz.JobKey job,
            DateTimeOffset? fireTime, string reason, long count);

        [LoggerMessage(Level = LogLevel.Error, Message = "misfire 落痕失败（不影响调度）：{Trigger}")]
        public static partial void LogError2(ILogger logger, Exception exception, Quartz.TriggerKey trigger);
    }
}

/// <summary>
/// misfire 结构化原因码（sys_job_log.misfire_reason_code）：
/// 只写客观可判定的分类，不推断业务根因。
/// </summary>
public static class JobMisfireReasons
{
    /// <summary>调度器未运行（standby / 关闭中 / 未启动）</summary>
    public const string SchedulerNotRunning = "scheduler_not_running";

    /// <summary>同一任务上次触发仍在执行（线程池阻塞或任务卡住）</summary>
    public const string JobInExecution = "job_in_execution";

    /// <summary>无法归入已知分类</summary>
    public const string Unknown = "unknown";
}
