using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.System.AiSkills;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Scheduling.Jobs;

/// <summary>
/// 技能存储回收：清理逻辑删除超过宽限期（<c>Retention:SkillGraceDays</c>，默认 7 天）的版本快照
/// OSS 字节与 sys_oss 记录；版本行保留为历史墓碑并写 <c>recycle_time</c> 出队。
/// 回收规则（活动引用二次校验、失败保留重试）在 <see cref="AiSkillStorageRecycler"/> 实现；
/// 执行器经作用域直连该服务，不经 Mediator（命令处理器只被管理端宿主的 Mediator 注册面覆盖）。
/// </summary>
[JobExecutor("skillRecycle", Group = "mudadmin", Description = "回收宽限期内的技能存储", CustomSchedulable = true,
    ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}")]
public sealed class SkillRecycleJob(
    ILogger<SkillRecycleJob> logger,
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
        var recycler = scope.ServiceProvider.GetRequiredService<AiSkillStorageRecycler>();

        var result = await recycler.RecycleAsync(BatchSize, ct);
        return JobExecutionResult.Success(
            $"回收技能存储 {result.Recycled} 个（跳过仍被引用 {result.SkippedReferenced} 个，"
            + $"对象删除失败 {result.ObjectDeleteFailed} 个）");
    }
}
