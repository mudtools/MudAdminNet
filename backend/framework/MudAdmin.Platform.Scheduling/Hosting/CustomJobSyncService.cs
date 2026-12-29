using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 自定义定时任务收敛器（IHostedService）：启动立即执行一次，随后每 15 秒读取 sys_job 定义快照并收敛本调度器拓扑。
/// 只允许执行端运行（管理端由装配处按 ManageOnly 过滤）；读取失败保留现有拓扑并跳过本轮，
/// 绝不把异常当作空集合（空集合会把全部自定义触发器删光）。
/// 持续失败只在首次与恢复时各记一条日志，避免每轮刷屏。
/// </summary>
public sealed partial class CustomJobSyncService(
    IServiceScopeFactory scopeFactory,
    string schedulerName,
    MudAdmin.SharedKernel.Options.SchedulingOptions scheduling,
    IJobExecutorRegistry registry,
    IReadOnlyCollection<string>? scopeExecutorNames,
    IOptions<DisplayOptions> displayOptions,
    ILogger<CustomJobSyncService> logger) : BackgroundService
{
    private bool _failureReported;

    /// <summary>收敛链路源：为后台轮询建立 Activity，使收敛日志经 TraceIdEnricher 携带追踪 ID</summary>
    private static readonly ActivitySource SyncActivitySource = new(TelemetryNames.PlatformActivitySource);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(CustomJobConstants.SyncIntervalSeconds);
        using (SyncActivitySource.StartActivity("custom.job.sync.start", ActivityKind.Internal))
        {
            Log.Started(logger, schedulerName);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            if (!await ExecuteRoundAsync(stoppingToken))
            {
                return;
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>执行单轮收敛：Activity 覆盖成功与失败日志，两者共享同一 TraceId</summary>
    internal async Task<bool> ExecuteRoundAsync(CancellationToken stoppingToken)
    {
        using var activity = SyncActivitySource.StartActivity("custom.job.sync", ActivityKind.Internal);
        activity?.SetTag("scheduler.name", schedulerName);
        try
        {
            await SyncOnceAsync(stoppingToken);
            MarkRoundSucceeded();
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            MarkRoundFailed(ex);
        }

        return true;
    }

    /// <summary>单轮收敛：读取定义快照（失败即降级跳过），成功后在作用域内取调度器与注册表执行拓扑写入</summary>
    internal async Task SyncOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        // 读取失败直接向上抛出：本轮不得进入拓扑写入，否则空集合会被当成“全部删除”
        var definitions = await scope.ServiceProvider.GetRequiredService<ICustomJobDefinitionSource>()
            .LoadAllAsync(cancellationToken);

        var schedulerFactory = scope.ServiceProvider.GetRequiredKeyedService<ISchedulerFactory>(schedulerName);
        var scheduler = await schedulerFactory.LookupScheduler(schedulerName, cancellationToken)
            ?? throw new InvalidOperationException($"未找到调度器 {schedulerName}：本端 Quartz 未注册或名称不匹配");

        await CustomJobTopology.SyncOnceAsync(
            new TopologyContext(scheduler, registry, scheduling, displayOptions.Value.Resolve(), logger, scopeExecutorNames),
            definitions, cancellationToken);
    }

    /// <summary>记录本轮失败：仅首次上报，避免 15 秒周期把同一故障刷成几十上百条</summary>
    internal void MarkRoundFailed(Exception exception)
    {
        if (_failureReported)
        {
            return;
        }

        _failureReported = true;
        Log.SyncFailed(logger, exception);
    }

    /// <summary>记录恢复：仅在确实处于失败态时补一条，与首次失败配对</summary>
    internal void MarkRoundSucceeded()
    {
        if (!_failureReported)
        {
            return;
        }

        _failureReported = false;
        Log.SyncRecovered(logger, schedulerName);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "自定义任务收敛器已启动：调度器 {Scheduler}")]
        public static partial void Started(ILogger<CustomJobSyncService> logger, string scheduler);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "自定义任务收敛失败（含定义源读取失败）：保留现有拓扑并等待下一轮")]
        public static partial void SyncFailed(ILogger<CustomJobSyncService> logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "自定义任务收敛已恢复：调度器 {Scheduler}")]
        public static partial void SyncRecovered(ILogger<CustomJobSyncService> logger, string scheduler);
    }
}
