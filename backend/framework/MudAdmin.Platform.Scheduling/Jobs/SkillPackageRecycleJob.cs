using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.System;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Scheduling.Jobs;

/// <summary>
/// 技能包存储回收：清理逻辑删除超过宽限期（<c>Retention:SkillPackageGraceDays</c>，默认 7 天）的版本行
/// OSS 字节与 sys_oss 记录；技能包行本身保留为历史墓碑（列表已过滤，版本号连续性不受影响）。
/// 任务只做调度与结果上报，回收规则（引用二次校验、失败保留重试、<c>recycle_time</c> 出队）在
/// <see cref="SysAiSkillPackageHandlers"/> 实现。归位于平台调度程序集，JobWorker 与合并执行端
/// 均可经执行器程序集扫描注册，不依赖单个执行端宿主程序集。
/// </summary>
[JobExecutor("skillPackageRecycle", Group = "mudadmin", Description = "回收宽限期内的技能包存储", CustomSchedulable = true,
    ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}")]
public sealed class SkillPackageRecycleJob(
    ILogger<SkillPackageRecycleJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    IServiceScopeFactory scopeFactory) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>单批回收行数（控制 IN 参数数量与单次执行时长）</summary>
    private const int BatchSize = 100;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<Mediator.IMediator>();

        var result = await mediator.Send(new RecycleAiSkillPackageStorageCommand(BatchSize), ct);
        return JobExecutionResult.Success(
            $"回收技能包存储 {result.Recycled} 个（跳过仍被引用 {result.SkippedReferenced} 个，"
            + $"对象删除失败 {result.ObjectDeleteFailed} 个）");
    }
}