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
        var scheduling = options.Value;
        var scheduler = await schedulerFactory.LookupScheduler(scheduling.SchedulerName, cancellationToken)
            ?? throw new InvalidOperationException($"未找到调度器 {scheduling.SchedulerName}：本端 Quartz 未注册或名称不匹配");

        // misfire 落痕监听：单例随调度器存活，落库经 scope 解析 Scoped IFreeSql
        scheduler.ListenerManager.AddTriggerListener(
            new JobAuditTriggerListener(scopeFactory, loggerFactory.CreateLogger<JobAuditTriggerListener>()),
            [Matchers.AllTriggers()]);

        var manageOnly = scheduling.ManageOnly;
        // 拓扑写入权：共享 AdoJobStore 时只允许执行端写入（管理端并发 AddJob(Replace) 会覆盖执行端
        // 运行期回写的 wfContext/JobDetail）；RAM 模式下管理端就是唯一持有 JobStore 的宿主，仍需注册。
        var writeTopology = !manageOnly || !scheduling.UseAdoStore;
        // 调度模式是运维判断"管理面是否可信"的前提（docs/需求说明-01-系统基础设施.md）：启动首行明确打印
        Log.LogInformation0(logger, scheduling.UseAdoStore ? "AdoJobStore" : "RAMJobStore",
            manageOnly ? "管理端（不建触发器、不启动调度器）" : "执行端",
            scheduling.InstanceRegistry,
            scheduling.UseAdoStore ? string.Empty : "（RAM 模式下管理端与执行端不共享 JobStore，调度中心将降级为只读）");

        if (!writeTopology)
        {
            Log.LogInformation5(logger);
            return;
        }

        // 时区唯一来源：Display:TimeZone（与 Excel 导出同源，避免两处各配一份导致解释偏移）
        await ApplyTopologyAsync(scheduler, registry, scheduling, manageOnly,
            displayOptions.Value.Resolve(), logger, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// 把一套调度配置（<see cref="SchedulingOptions"/>）落到指定调度器：注册 JobDetail/Trigger、为未配置
    /// 执行器登记 durable job、并清理陈旧触发器。
    /// <para>
    /// 抽出为静态方法是为了让「合并执行端」（一个进程内多套具名调度器）复用同一份拓扑逻辑，避免分叉。
    /// <paramref name="scopeExecutorNames"/> 限定 durable 与执行器归属范围：合并执行端的注册表是全局并集，
    /// 必须按执行端切分，避免把 A 执行端的执行器误注册进 B 调度器；单调度器宿主传 null 表示全部归属本端。
    /// </para>
    /// </summary>
    internal static async Task ApplyTopologyAsync(
        IScheduler scheduler,
        IJobExecutorRegistry registry,
        SchedulingOptions scheduling,
        bool manageOnly,
        TimeZoneInfo cronZone,
        ILogger logger,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? scopeExecutorNames = null)
    {
        var configured = scheduling.Jobs;

        // 1) 配置的任务：注册 JobDetail +（非 ManageOnly 时）Trigger（存在同名执行器才注册）
        foreach (var job in configured)
        {
            var descriptor = registry.Resolve(job.Type);
            if (descriptor is null)
            {
                // 配置了本端不存在的执行器：启动即失败。静默跳过会让"配错执行器名/本端未加载该模块"
                // 长期不触发且无人察觉（docs/需求说明-01-系统基础设施.md §9.3.1）。
                Log.LogError1(logger, job.Name, job.Type);
                throw new InvalidOperationException($"Scheduling:Jobs 中 {job.Name} 指向的执行器 {job.Type} 不存在，拒绝启动");
            }

            var detail = CreateJobDetail(descriptor, job,
                await ReadPersistedWfContextAsync(scheduler, new JobKey(descriptor.Name, job.Group), cancellationToken));
            await scheduler.AddJob(detail, new AddJobOptions { Replace = true }, cancellationToken);
            Log.LogInformation2(logger, job.Name, job.Type);

            if (manageOnly)
            {
                continue; // 管理端宿主不创建触发器，调度执行由执行端承担
            }

            var trigger = BuildTrigger(detail.Key, job, cronZone);
            if (trigger is not null)
            {
                await EnsureTriggerAsync(scheduler, trigger, cancellationToken);
                Log.LogInformation3(logger, job.Name, job.Cron ?? (job.IntervalSeconds is not null ? $"每 {job.IntervalSeconds}s" : "立即触发一次"));
            }
        }

        // 2) 未配置的执行器：注册为 durable job（无触发器，管理 API 手动触发）。
        //    仅登记归属于本调度器的执行器（scope=null 表示全部归属本端）。
        foreach (var descriptor in registry.All.Values)
        {
            if (scopeExecutorNames is not null && !scopeExecutorNames.Contains(descriptor.Name))
            {
                continue;
            }

            if (configured.Any(j => string.Equals(j.Type, descriptor.Name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var key = new JobKey(descriptor.Name, descriptor.Group);
            var detail = JobBuilder.Create().OfType(descriptor.JobType)
                .WithIdentity(key)
                .WithDescription(descriptor.Description)
                .StoreDurably()
                .UsingJobData(MudAdminJob.ExecutorNameKey, descriptor.Name)
                .UsingJobData(MudAdminJob.JobParamsKey, string.Empty)
                // AdoJobStore UseProperties=true 要求 JobDataMap 全为字符串（读取侧 GetInt 会解析）
                .UsingJobData(MudAdminJob.MaxRetryTimesKey, descriptor.MaxRetryTimes.ToString(CultureInfo.InvariantCulture))
                .UsingJobData(MudAdminJob.RetryIntervalKey, descriptor.RetryInterval.ToString(CultureInfo.InvariantCulture))
                .Build();
            var persistedWfContext = await ReadPersistedWfContextAsync(scheduler, key, cancellationToken);
            if (!string.IsNullOrEmpty(persistedWfContext))
            {
                detail.JobDataMap[MudAdminJob.WfContextKey] = persistedWfContext;
            }

            await scheduler.AddJob(detail, new AddJobOptions { Replace = true }, cancellationToken);
            Log.LogInformation4(logger, descriptor.Name);
        }

        // 3) 期望态对账：只清理本系统管理的 {Name}-trigger，保留 JobDetail 与手动触发（MT_*），
        //    使"删除配置项 / Cron 改为无触发器 / 触发器改名"在重启后收敛，而不是留下陈旧触发器继续跑。
        if (!manageOnly)
        {
            await ReconcileTriggersAsync(scheduler, configured, logger, cancellationToken);
        }
    }

    /// <summary>
    /// 任务身份 = 执行器名（docs/需求说明-01-系统基础设施.md）：管理端按执行器名触发/暂停/查日志，
    /// 配置里的 <see cref="JobScheduleOptions.Name"/> 只作为显示别名写入 displayName，
    /// 避免出现"注册用配置名、触发用执行器名"导致的手动触发失效。
    /// </summary>
    private static IJobDetail CreateJobDetail(JobExecutorDescriptor descriptor, JobScheduleOptions job, string? persistedWfContext)
        => JobBuilder.Create().OfType(descriptor.JobType)
            .WithIdentity(descriptor.Name, job.Group)
            .WithDescription(descriptor.Description ?? job.Name)
            .StoreDurably()
            .UsingJobData(MudAdminJob.ExecutorNameKey, descriptor.Name)
            .UsingJobData("displayName", job.Name)
            .UsingJobData(MudAdminJob.JobParamsKey, job.Params ?? string.Empty)
            // 执行期由 DAG 任务回写的上下文不能因重启丢失（配置不承载 wfContext）
            .UsingJobData(MudAdminJob.WfContextKey, persistedWfContext ?? string.Empty)
            // 重试策略单一来源：配置覆盖 → 特性声明 → 缺省值；解析结果落在 JobDetail，执行期直接读取
            .UsingJobData(MudAdminJob.MaxRetryTimesKey,
                (job.MaxRetryTimes ?? descriptor.MaxRetryTimes).ToString(CultureInfo.InvariantCulture))
            .UsingJobData(MudAdminJob.RetryIntervalKey,
                (job.RetryInterval ?? descriptor.RetryInterval).ToString(CultureInfo.InvariantCulture))
            .Build();

    /// <summary>读取已持久化的 DAG 上下文（JobDetail 不存在时返回 null）</summary>
    private static async Task<string?> ReadPersistedWfContextAsync(IScheduler scheduler, JobKey key, CancellationToken ct)
    {
        var existing = await scheduler.GetJobDetail(key, ct);
        return existing?.JobDataMap.GetString(MudAdminJob.WfContextKey);
    }

    /// <summary>
    /// 幂等写入触发器：不存在则以 Keep 入队（并发启动不会互相覆盖）；计划未变则完全不动，
    /// 避免重启把 NextFireTime 重排；计划变更才替换为最新配置。
    /// 替换会把触发态重置为 Normal，因此替换前记录"触发器暂停 / 分组暂停"并在替换后恢复。
    /// </summary>
    private static async Task EnsureTriggerAsync(IScheduler scheduler, ITrigger trigger, CancellationToken ct)
    {
        var existing = await scheduler.GetTrigger(trigger.Key, ct);
        if (existing is null)
        {
            await scheduler.ScheduleTrigger(trigger, TriggerConflict.Keep, ct);
            return;
        }

        if (SameSchedule(existing, trigger))
        {
            return;
        }

        var paused = await scheduler.GetTriggerState(trigger.Key, ct) == TriggerState.Paused
                     || await scheduler.IsJobGroupPaused(trigger.Key.Group, ct);
        await scheduler.ScheduleTrigger(trigger, TriggerConflict.Replace, ct);
        if (paused && await scheduler.GetTriggerState(trigger.Key, ct) != TriggerState.Paused)
        {
            await scheduler.PauseTrigger(trigger.Key, ct);
        }
    }

    /// <summary>计划等价判定（Cron 表达式/时区/间隔与 misfire 策略一致即视为未变）</summary>
    private static bool SameSchedule(ITrigger existing, ITrigger desired) => (existing, desired) switch
    {
        (ICronTrigger a, ICronTrigger b) =>
            string.Equals(a.CronExpressionString, b.CronExpressionString, StringComparison.Ordinal)
            && a.TimeZone.Id == b.TimeZone.Id
            && a.MisfireInstruction == b.MisfireInstruction,
        (ISimpleTrigger a, ISimpleTrigger b) =>
            a.RepeatInterval == b.RepeatInterval
            && a.RepeatCount == b.RepeatCount
            && a.MisfireInstruction == b.MisfireInstruction,
        _ => false
    };

    /// <summary>
    /// 期望态对账：调度器内本系统的触发器（键名以 <c>-trigger</c> 结尾且与被调度的 JobDetail 同组）
    /// 若不在当前配置的期望集合中则删除。只删触发器不删 JobDetail，也不触碰手动触发（默认组 MT_*）。
    /// </summary>
    private static async Task ReconcileTriggersAsync(IScheduler scheduler,
        IReadOnlyCollection<JobScheduleOptions> configured, ILogger logger, CancellationToken ct)
    {
        var desired = configured
            .Where(job => !string.IsNullOrWhiteSpace(job.Cron) || job.IntervalSeconds is > 0)
            .Select(job => new TriggerKey($"{job.Name}-trigger", job.Group))
            .ToHashSet();

        var jobKeys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        foreach (var jobKey in jobKeys)
        {
            var triggers = await scheduler.GetTriggersOfJob(jobKey, ct);
            var stale = triggers
                .Where(t => t.Key.Group == jobKey.Group
                            && t.Key.Name.EndsWith("-trigger", StringComparison.Ordinal)
                            && !desired.Contains(t.Key))
                .Select(t => t.Key)
                .ToList();
            if (stale.Count == 0)
            {
                continue;
            }

            await scheduler.UnscheduleJobs(stale, ct);
            Log.LogInformation6(logger, jobKey.Name, stale.Count);
        }
    }

    /// <summary>
    /// 构建触发器：Cron 优先；其次固定间隔（RepeatForever）；都没有 → 立即触发一次。
    /// misfire 策略显式声明：Cron 错过后补跑一次（对齐源端补偿语义），Simple 立即补跑且不追加次数。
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

        [LoggerMessage(Level = LogLevel.Error, Message = "配置的任务 {Name} 指向不存在的执行器 {Type}")]
        public static partial void LogError1(ILogger logger, string name, string type);

        [LoggerMessage(Level = LogLevel.Information, Message = "已注册任务 {Name}（执行器 {Type}）")]
        public static partial void LogInformation2(ILogger logger, string name, string type);

        [LoggerMessage(Level = LogLevel.Information, Message = "已注册触发器 {Name}：{Schedule}")]
        public static partial void LogInformation3(ILogger logger, string name, string schedule);

        [LoggerMessage(Level = LogLevel.Information, Message = "已注册执行器任务 {Name}（手动触发）")]
        public static partial void LogInformation4(ILogger logger, string name);

        [LoggerMessage(Level = LogLevel.Information, Message = "管理端共享 AdoJobStore：任务拓扑由执行端注册，本进程不写入")]
        public static partial void LogInformation5(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "已清理任务 {Job} 的 {Count} 个过期触发器")]
        public static partial void LogInformation6(ILogger logger, string job, int count);

    }
}