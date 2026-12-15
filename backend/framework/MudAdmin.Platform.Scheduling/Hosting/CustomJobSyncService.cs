using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Platform.Scheduling.Hosting;

/// <summary>
/// 自定义定时任务收敛器（IHostedService）：启动立即执行一次，随后每 15 秒读取 sys_job 定义快照并收敛本调度器拓扑。
/// 只允许执行端运行（管理端由装配处按 ManageOnly 过滤）；读取失败保留现有拓扑并跳过本轮，
/// 绝不把异常当作空集合（空集合会把全部自定义触发器删光）。
/// </summary>
public sealed partial class CustomJobSyncService(
    IServiceScopeFactory scopeFactory,
    string schedulerName,
    IJobExecutorRegistry registry,
    IOptions<DisplayOptions> displayOptions,
    ILogger<CustomJobSyncService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(CustomJobConstants.SyncIntervalSeconds);
        Log.Started(logger, schedulerName);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SyncOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.SyncFailed(logger, ex);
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

        await CustomJobTopology.SyncOnceAsync(scheduler, registry, definitions,
            displayOptions.Value.Resolve(), logger, cancellationToken);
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
    }
}
