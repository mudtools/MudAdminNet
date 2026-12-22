using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 调度器启动引导（IHostedService）：启动时把切片任务清单（<c>SchedulingSlices:*:Jobs</c>）注册为 Quartz JobDetail + Trigger，
/// 并对未配置触发器的执行器注册为 durable job（供管理 API/手动触发）。
/// 任务定义与触发调度分离。
/// </summary>
public sealed partial class JobSchedulerBootstrap(
    ISchedulerFactory schedulerFactory,
    IJobExecutorRegistry registry,
    IOptions<MudAdmin.SharedKernel.Options.SchedulingOptions> options,
    IOptions<DisplayOptions> displayOptions,
    IServiceScopeFactory scopeFactory,
    ILoggerFactory loggerFactory,
    ILogger<JobSchedulerBootstrap> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var scheduling = options.Value;
        var scheduler = await LookupSchedulerAsync(schedulerFactory, scheduling.SchedulerName,
            $"未找到调度器 {scheduling.SchedulerName}：本端 Quartz 未注册或名称不匹配", cancellationToken);

        // misfire 落痕监听：单例随调度器存活，落库经 scope 解析 Scoped IFreeSql
        AttachMisfireAuditListener(scheduler, scopeFactory, loggerFactory);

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
        await ApplyTopologyAsync(
            new TopologyContext(scheduler, registry, scheduling, displayOptions.Value.Resolve(), logger, null),
            cancellationToken);
    }

    /// <summary>按名解析调度器；未注册时抛错，文案由调用方按宿主语义给出。</summary>
    internal static async Task<IScheduler> LookupSchedulerAsync(ISchedulerFactory schedulerFactory, string schedulerName,
        string notFoundMessage, CancellationToken cancellationToken)
        => await schedulerFactory.LookupScheduler(schedulerName, cancellationToken)
           ?? throw new InvalidOperationException(notFoundMessage);

    /// <summary>挂 misfire 落痕监听器（每调度器各自一份）：单端与合并执行端共用，避免双份。</summary>
    internal static void AttachMisfireAuditListener(IScheduler scheduler, IServiceScopeFactory scopeFactory,
        ILoggerFactory loggerFactory)
    {
        scheduler.ListenerManager.AddTriggerListener(
            new JobAuditTriggerListener(scopeFactory, loggerFactory.CreateLogger<JobAuditTriggerListener>()),
            [Matchers.AllTriggers()]);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// 把一套调度配置（<see cref="MudAdmin.SharedKernel.Options.SchedulingOptions"/>）落到指定调度器：注册 JobDetail/Trigger、为未配置
    /// 执行器登记 durable job、并清理陈旧触发器。
    /// <para>
    /// 抽出为静态方法是为了让「合并执行端」（一个进程内多套具名调度器）复用同一份拓扑逻辑，避免分叉。
    /// </para>
    /// <para>
    /// 上下文经 <see cref="TopologyContext"/> 承载：调度器/注册表/配置/时区/日志/归属范围一处拼装，
    /// 避免多处调用各自重复长参数列表。其中 <see cref="TopologyContext.ScopeExecutorNames"/> 限定 durable
    /// 与执行器归属范围：合并执行端的注册表是全局并集，必须按执行端切分，避免把 A 执行端的执行器误注册进
    /// B 调度器；单调度器宿主传 null 表示全部归属本端。
    /// </para>
    /// </summary>
    internal static async Task ApplyTopologyAsync(TopologyContext context, CancellationToken cancellationToken)
    {
        var scheduler = context.Scheduler;
        var registry = context.Registry;
        var scheduling = context.Scheduling;
        var manageOnly = scheduling.ManageOnly;
        var cronZone = context.CronZone;
        var logger = context.Logger;
        var scopeExecutorNames = context.ScopeExecutorNames;
        var configured = scheduling.Jobs;

        // 1) 配置的任务：注册 JobDetail +（非 ManageOnly 时）Trigger（存在同名执行器才注册）
        foreach (var job in configured)
        {
            var descriptor = registry.Resolve(job.Type);
            if (descriptor is null)
            {
                // 配置了本端不存在的执行器：启动即失败。静默跳过会让"配错执行器名/本端未加载该模块"
                // 长期不触发且无人察觉（docs/需求说明-01-系统基础设施.md）。
                Log.LogError1(logger, job.Name, job.Type);
                throw new InvalidOperationException($"任务清单中 {job.Name} 指向的执行器 {job.Type} 不存在，拒绝启动");
            }

            var key = new JobKey(descriptor.Name, job.Group);
            var spec = new JobDefinitionSpec
            {
                Descriptor = descriptor,
                Key = key,
                DisplayName = job.Name,
                Description = descriptor.Description ?? job.Name,
                JobParams = job.Params,
                MaxRetryTimesOverride = job.MaxRetryTimes,
                RetryIntervalOverride = job.RetryInterval,
                PersistedWfContext = await JobTopology.ReadPersistedWfContextAsync(scheduler, key, cancellationToken)
            };
            var detail = JobTopology.CreateJobDetail(spec);
            await scheduler.AddJob(detail, new AddJobOptions { Replace = true }, cancellationToken);
            Log.LogInformation2(logger, job.Name, job.Type);

            if (manageOnly)
            {
                continue; // 管理端宿主不创建触发器，调度执行由执行端承担
            }

            var trigger = JobTopology.BuildTrigger(detail.Key, $"{job.Name}-trigger", job.Group,
                job.Cron, job.IntervalSeconds, cronZone);
            if (trigger is not null)
            {
                await JobTopology.EnsureTriggerAsync(scheduler, trigger, cancellationToken);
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
            var detail = JobTopology.CreateJobDetail(new JobDefinitionSpec
            {
                Descriptor = descriptor,
                Key = key,
                DisplayName = descriptor.Name,
                Description = descriptor.Description,
                PersistedWfContext = await JobTopology.ReadPersistedWfContextAsync(scheduler, key, cancellationToken)
            });
            await scheduler.AddJob(detail, new AddJobOptions { Replace = true }, cancellationToken);
            Log.LogInformation4(logger, descriptor.Name);
        }

        // 3) 期望态对账：只清理本系统管理的 {Name}-trigger，保留 JobDetail 与手动触发（MT_*），
        //    使"删除配置项 / Cron 改为无触发器 / 触发器改名"在重启后收敛，而不是留下陈旧触发器继续跑。
        if (!manageOnly)
        {
            await JobTopology.ReconcileSystemTriggersAsync(scheduler, configured, logger, cancellationToken);
        }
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
    }
}
