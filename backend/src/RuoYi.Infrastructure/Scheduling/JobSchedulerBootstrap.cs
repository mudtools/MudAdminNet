using System.Globalization;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using RuoYi.Api.Contracts.Scheduling;

using SchedulingOptions = RuoYi.SharedKernel.Options.SchedulingOptions;

namespace RuoYi.Infrastructure.Scheduling;

/// <summary>
/// 调度器启动引导（IHostedService）：启动时把配置的 <c>Scheduling:Jobs</c> 注册为 Quartz JobDetail + Trigger，
/// 并对未配置触发器的执行器注册为 durable job（供管理 API/手动触发）。
/// 对应源端 SnailJob 服务端任务注册（sj_job）语义：任务定义与触发调度分离。
/// </summary>
public sealed class JobSchedulerBootstrap(
    ISchedulerFactory schedulerFactory,
    IJobExecutorRegistry registry,
    IOptions<SchedulingOptions> options,
    ILogger<JobSchedulerBootstrap> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var scheduler = await schedulerFactory.GetScheduler(cancellationToken);
        var configured = options.Value.Jobs;
        var manageOnly = options.Value.ManageOnly;
        var cronZone = options.Value.ResolveTimeZone();

        // 1) 配置的任务：注册 JobDetail +（非 ManageOnly 时）Trigger（存在同名执行器才注册）
        foreach (var job in configured)
        {
            var descriptor = registry.Resolve(job.Type);
            if (descriptor is null)
            {
                logger.LogWarning("配置的任务 {Name} 指向不存在的执行器 {Type}，已跳过", job.Name, job.Type);
                continue;
            }

            var detail = CreateJobDetail(descriptor, job);
            await scheduler.AddJob(detail, new AddJobOptions { Replace = true }, cancellationToken);
            logger.LogInformation("已注册任务 {Name}（执行器 {Type}）", job.Name, job.Type);

            if (manageOnly)
            {
                continue; // 管理端宿主不创建触发器，调度执行由 JobWorker 承担
            }

            var trigger = BuildTrigger(detail.Key, job, cronZone);
            if (trigger is not null)
            {
                await scheduler.ScheduleJob(trigger, new ScheduleJobOptions(), cancellationToken);
                logger.LogInformation("已注册触发器 {Name}：{Schedule}", job.Name,
                    job.Cron ?? (job.IntervalSeconds is not null ? $"每 {job.IntervalSeconds}s" : "立即触发一次"));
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
            logger.LogInformation("已注册执行器任务 {Name}（手动触发）", descriptor.Name);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static IJobDetail CreateJobDetail(JobExecutorDescriptor descriptor, JobScheduleOptions job)
        => JobBuilder.Create().OfType(descriptor.JobType)
            .WithIdentity(job.Name, job.Group)
            .WithDescription(descriptor.Description ?? job.Name)
            .StoreDurably()
            .UsingJobData("executorName", descriptor.Name)
            .UsingJobData("jobParams", job.Params ?? string.Empty)
            .UsingJobData("maxRetryTimes", descriptor.MaxRetryTimes.ToString(CultureInfo.InvariantCulture))
            .UsingJobData("retryInterval", descriptor.RetryInterval.ToString(CultureInfo.InvariantCulture))
            .Build();

    /// <summary>构建触发器：Cron 优先；其次固定间隔（RepeatForever）；都没有 → 立即触发一次</summary>
    private static ITrigger? BuildTrigger(JobKey jobKey, JobScheduleOptions job, TimeZoneInfo cronZone)
    {
        var builder = TriggerBuilder.Create()
            .WithIdentity($"{job.Name}-trigger", job.Group);

        if (!string.IsNullOrWhiteSpace(job.Cron))
        {
            return builder.WithCronSchedule(job.Cron, b => b.InTimeZone(cronZone)).ForJob(jobKey).Build();
        }

        if (job.IntervalSeconds is > 0)
        {
            return builder.WithSimpleSchedule(s => s
                    .WithInterval(TimeSpan.FromSeconds(job.IntervalSeconds.Value))
                    .RepeatForever())
                .ForJob(jobKey)
                .Build();
        }

        return null; // 无触发器：durable job，管理 API TriggerJob
    }
}