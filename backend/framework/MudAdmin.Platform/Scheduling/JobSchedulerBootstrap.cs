using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// 调度器启动引导（IHostedService）：启动时把配置的 <c>Scheduling:Jobs</c> 注册为 Quartz JobDetail + Trigger，
/// 并对未配置触发器的执行器注册为 durable job（供管理 API/手动触发）。
/// 对应源端 SnailJob 服务端任务注册（sj_job）语义：任务定义与触发调度分离。
/// </summary>
public sealed partial class JobSchedulerBootstrap(
    ISchedulerFactory schedulerFactory,
    IJobExecutorRegistry registry,
    IOptions<SchedulingOptions> options,
    IOptions<DisplayOptions> displayOptions,
    IServiceScopeFactory scopeFactory,
    ILoggerFactory loggerFactory,
    ILogger<JobSchedulerBootstrap> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var scheduler = await schedulerFactory.GetScheduler(cancellationToken);

        // misfire 落痕监听（J4）：单例随调度器存活，落库经 scope 解析 Scoped IFreeSql
        scheduler.ListenerManager.AddTriggerListener(
            new JobAuditTriggerListener(scopeFactory, loggerFactory.CreateLogger<JobAuditTriggerListener>()),
            [Matchers.AllTriggers()]);

        var configured = options.Value.Jobs;
        var manageOnly = options.Value.ManageOnly;
        // 调度模式是运维判断"管理面是否可信"的前提（docs v2.0 §D2）：启动首行明确打印
        Log.LogInformation0(logger, options.Value.UseAdoStore ? "AdoJobStore" : "RAMJobStore",
            manageOnly ? "管理端（不建触发器）" : "执行端",
            options.Value.InstanceRegistry,
            options.Value.UseAdoStore ? string.Empty : "（RAM 模式下管理端与执行端不共享 JobStore，调度中心将降级为只读）");
        // 时区唯一来源：Display:TimeZone（与 Excel 导出同源，避免两处各配一份导致解释偏移）
        var cronZone = displayOptions.Value.Resolve();

        // 1) 配置的任务：注册 JobDetail +（非 ManageOnly 时）Trigger（存在同名执行器才注册）
        foreach (var job in configured)
        {
            var descriptor = registry.Resolve(job.Type);
            if (descriptor is null)
            {
                Log.LogWarning1(logger, job.Name, job.Type);
                continue;
            }

            var detail = CreateJobDetail(descriptor, job);
            await scheduler.AddJob(detail, new AddJobOptions { Replace = true }, cancellationToken);
            Log.LogInformation2(logger, job.Name, job.Type);

            if (manageOnly)
            {
                continue; // 管理端宿主不创建触发器，调度执行由 JobWorker 承担
            }

            var trigger = BuildTrigger(detail.Key, job, cronZone);
            if (trigger is not null)
            {
                await scheduler.ScheduleJob(trigger, new ScheduleJobOptions(), cancellationToken);
                Log.LogInformation3(logger, job.Name, job.Cron ?? (job.IntervalSeconds is not null ? $"每 {job.IntervalSeconds}s" : "立即触发一次"));
            }
        }

        // 2) 未配置的执行器：注册为 durable job（无触发器，管理 API 手动触发）
        foreach (var descriptor in registry.All.Values)
        {
            if (configured.Any(j => string.Equals(j.Type, descriptor.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var detail = JobBuilder.Create().OfType(descriptor.JobType)
                .WithIdentity(descriptor.Name, descriptor.Group)
                .WithDescription(descriptor.Description)
                .StoreDurably()
                .UsingJobData("executorName", descriptor.Name)
                .UsingJobData("jobParams", string.Empty)
                // AdoJobStore UseProperties=true 要求 JobDataMap 全为字符串（读取侧 GetInt 会解析）
                .UsingJobData("maxRetryTimes", descriptor.MaxRetryTimes.ToString(CultureInfo.InvariantCulture))
                .UsingJobData("retryInterval", descriptor.RetryInterval.ToString(CultureInfo.InvariantCulture))
                .Build();
            await scheduler.AddJob(detail, new AddJobOptions { Replace = true }, cancellationToken);
            Log.LogInformation4(logger, descriptor.Name);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// 任务身份 = 执行器名（docs v2.0 §D1）：管理端按执行器名触发/暂停/查日志，
    /// 配置里的 <see cref="JobScheduleOptions.Name"/> 只作为显示别名写入 displayName，
    /// 避免出现"注册用配置名、触发用执行器名"导致的手动触发失效。
    /// </summary>
    private static IJobDetail CreateJobDetail(JobExecutorDescriptor descriptor, JobScheduleOptions job)
        => JobBuilder.Create().OfType(descriptor.JobType)
            .WithIdentity(descriptor.Name, job.Group)
            .WithDescription(descriptor.Description ?? job.Name)
            .StoreDurably()
            .UsingJobData("executorName", descriptor.Name)
            .UsingJobData("displayName", job.Name)
            .UsingJobData("jobParams", job.Params ?? string.Empty)
            .UsingJobData("maxRetryTimes", descriptor.MaxRetryTimes.ToString(CultureInfo.InvariantCulture))
            .UsingJobData("retryInterval", descriptor.RetryInterval.ToString(CultureInfo.InvariantCulture))
            .Build();

    /// <summary>
    /// 构建触发器：Cron 优先；其次固定间隔（RepeatForever）；都没有 → 立即触发一次。
    /// misfire 策略显式声明（J4）：Cron 错过后补跑一次（对齐源端补偿语义），Simple 立即补跑且不追加次数。
    /// </summary>
    internal static ITrigger? BuildTrigger(JobKey jobKey, JobScheduleOptions job, TimeZoneInfo cronZone)
    {
        var builder = TriggerBuilder.Create()
            .WithIdentity($"{job.Name}-trigger", job.Group);

        if (!string.IsNullOrWhiteSpace(job.Cron))
        {
            return builder.WithCronSchedule(job.Cron, b => b
                    .InTimeZone(cronZone)
                    .WithMisfireInstruction(CronTriggerMisfireInstruction.FireAndProceed))
                .ForJob(jobKey)
                .Build();
        }

        if (job.IntervalSeconds is > 0)
        {
            return builder.WithSimpleSchedule(s => s
                    .WithInterval(TimeSpan.FromSeconds(job.IntervalSeconds.Value))
                    .RepeatForever()
                    .WithMisfireInstruction(SimpleTriggerMisfireInstruction.NowWithExistingCount))
                .ForJob(jobKey)
                .Build();
        }

        return null; // 无触发器：durable job，管理 API TriggerJob
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "调度模式：{Store}｜{Role}｜实例注册表 {Registry}{Hint}")]
        public static partial void LogInformation0(ILogger logger, string store, string role, string registry, string hint);

        [LoggerMessage(Level = LogLevel.Warning, Message = "配置的任务 {Name} 指向不存在的执行器 {Type}，已跳过")]
        public static partial void LogWarning1(ILogger logger, string name, string type);

        [LoggerMessage(Level = LogLevel.Information, Message = "已注册任务 {Name}（执行器 {Type}）")]
        public static partial void LogInformation2(ILogger logger, string name, string type);

        [LoggerMessage(Level = LogLevel.Information, Message = "已注册触发器 {Name}：{Schedule}")]
        public static partial void LogInformation3(ILogger logger, string name, string schedule);

        [LoggerMessage(Level = LogLevel.Information, Message = "已注册执行器任务 {Name}（手动触发）")]
        public static partial void LogInformation4(ILogger logger, string name);

    }
}