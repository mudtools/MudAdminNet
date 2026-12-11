using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.System.Ports;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Platform.Scheduling;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.JobWorker.Jobs;

/// <summary>
/// 技能包存储回收任务（PRD-26 §M4）：清理逻辑删除超过宽限期（<c>Ai:Skill:RecycleGraceDays</c>，默认 7 天）的
/// 版本行的 OSS 字节与 sys_oss 记录；技能包行本身保留为历史墓碑（列表已过滤，版本号连续性不受影响）。
/// <para>
/// 删除前二次校验引用与 del_flag（防误删仍被绑定的对象）；单批中断后重跑幂等
/// （OSS 记录删除后再查不到，不会重复清理）。
/// </para>
/// </summary>
[JobExecutor("skillPackageRecycle", Group = "mudadmin", Description = "回收宽限期内的技能包存储")]
public sealed partial class SkillPackageRecycleJob(
    ILogger<SkillPackageRecycleJob> logger,
    IJobRetryPolicy retryPolicy,
    IJobLogWriter jobLogWriter,
    ISysAiSkillPackageRepository repository,
    ISysOssRepository ossRepository,
    IOssProviderResolver ossResolver,
    IAiAgentSkillStore skillStore,
    TimeProvider timeProvider,
    IOptions<AiOptions> options) : MudAdminJob(logger, retryPolicy, jobLogWriter)
{
    /// <summary>单批回收行数（控制 IN 参数数量与单次执行时长）</summary>
    private const int BatchSize = 100;

    protected override async Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context,
        CancellationToken ct)
    {
        var graceDays = options.Value.Skill.RecycleGraceDays;
        if (graceDays <= 0)
        {
            return JobExecutionResult.Success("未配置技能包回收宽限期，跳过清理");
        }

        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-graceDays);
        var rows = await repository.ListDeletedBeforeAsync(cutoff, BatchSize, ct);
        if (rows.Count == 0)
        {
            return JobExecutionResult.Success("无待回收的技能包存储");
        }

        var recycled = 0;
        var skippedReferenced = 0;
        var objectDeleteFailed = 0;
        foreach (var row in rows)
        {
            // 二次校验：仍被智能体版本引用的不清理（宽限期内出现引用即视为有人工干预意图）
            if (await skillStore.CountReferencesAsync(row.Id, ct) > 0)
            {
                skippedReferenced++;
                Log.LogSkippedReferenced(Logger, row.Id, row.Name, row.Version);
                continue;
            }

            var oss = await ossRepository.GetAsync(row.ZipOssId, ct);
            if (oss is not null)
            {
                try
                {
                    var provider = await ossResolver.ResolveAsync(oss.Service, ct);
                    await provider.DeleteAsync(oss.FileName, ct);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 存储对象删除失败不阻断记录清理（与 OSS 删除命令同口径），残留由对账兜底
                    objectDeleteFailed++;
                }

                await ossRepository.DeleteAsync(new[] { oss.OssId }, ct);
            }

            recycled++;
        }

        Log.LogRecycled(Logger, recycled, skippedReferenced, objectDeleteFailed, cutoff);
        return JobExecutionResult.Success(
            $"回收技能包存储 {recycled} 个（跳过仍被引用 {skippedReferenced} 个，对象删除失败 {objectDeleteFailed} 个）");
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "已回收技能包存储 {Recycled} 个（跳过仍被引用 {SkippedReferenced} 个，对象删除失败 {ObjectDeleteFailed} 个，截止 {Cutoff}）")]
        public static partial void LogRecycled(ILogger logger, int recycled, int skippedReferenced,
            int objectDeleteFailed, DateTime cutoff);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能包 #{Id} {Name} v{Version} 已被智能体引用，跳过存储回收")]
        public static partial void LogSkippedReferenced(ILogger logger, long id, string name, int version);
    }
}
