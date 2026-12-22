using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.System.AiSkills;

/// <summary>
/// 技能存储回收核心逻辑：清理逻辑删除超过宽限期（<c>Retention:SkillGraceDays</c>，默认 7 天）的版本快照
/// OSS 字节与 <c>sys_oss</c> 记录；版本行保留为历史墓碑并写 <c>recycle_time</c> 出队。
/// 回收规则（活动引用二次校验、失败保留重试）在此唯一实现。
/// 调度执行器（skillRecycle）直接解析本服务执行，不经 Mediator：
/// 命令处理器只被管理端宿主的 Mediator 注册面覆盖，执行端按白名单扫描会静默缺失处理器。
/// </summary>
public sealed partial class AiSkillStorageRecycler(
    ISysAiSkillVersionRepository versionRepository,
    ISysOssRepository ossRepository,
    IOssProviderResolver ossResolver,
    AiSkillReferenceGuard referenceGuard,
    IOptionsMonitor<RetentionOptions> retention,
    TimeProvider timeProvider,
    ILogger<AiSkillStorageRecycler> logger)
{
    /// <summary>执行一轮回收，返回（回收数、跳过仍被引用数、对象删除失败数）。</summary>
    public async ValueTask<AiSkillRecycleResult> RecycleAsync(int batchSize, CancellationToken cancellationToken)
    {
        var graceDays = retention.CurrentValue.SkillGraceDays;
        if (graceDays <= 0)
        {
            return new AiSkillRecycleResult(0, 0, 0);
        }

        batchSize = Math.Max(1, batchSize);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = now.AddDays(-graceDays);
        var rows = await versionRepository.ListDeletedBeforeAsync(cutoff, batchSize, cancellationToken);
        if (rows.Count == 0)
        {
            return new AiSkillRecycleResult(0, 0, 0);
        }

        var recycled = 0;
        var skippedReferenced = 0;
        var objectDeleteFailed = 0;
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await referenceGuard.CountActiveReferencesAsync(row.Id, cancellationToken) > 0)
            {
                skippedReferenced++;
                Log.RecycleSkippedReferenced(logger, row.Id, row.SkillId, row.VersionNo);
                continue;
            }

            var oss = await ossRepository.GetAsync(row.ZipOssId, cancellationToken);
            if (oss is not null)
            {
                try
                {
                    var provider = await ossResolver.ResolveAsync(oss.Service, cancellationToken);
                    await provider.DeleteAsync(oss.FileName, cancellationToken);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    objectDeleteFailed++;
                    Log.RecycleObjectDeleteFailed(logger, ex, row.Id, oss.FileName);
                    continue;
                }
                await ossRepository.DeleteAsync([oss.OssId], cancellationToken);
            }

            row.MarkRecycled(now);
            await versionRepository.MarkRecycledAsync(row, cancellationToken);
            recycled++;
        }

        Log.RecycleCompleted(logger, recycled, skippedReferenced, objectDeleteFailed, cutoff);
        return new AiSkillRecycleResult(recycled, skippedReferenced, objectDeleteFailed);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "已回收技能版本存储 {Recycled} 个（跳过仍被引用 {SkippedReferenced} 个，对象删除失败 {ObjectDeleteFailed} 个，截止 {Cutoff}）")]
        public static partial void RecycleCompleted(ILogger logger, int recycled, int skippedReferenced,
            int objectDeleteFailed, DateTime cutoff);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能 #{SkillId} 的版本 v{VersionNo}（版本 #{Id}）已被智能体引用，跳过存储回收")]
        public static partial void RecycleSkippedReferenced(ILogger logger, long id, long skillId, int versionNo);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能版本 #{Id} 的存储对象 {ObjectKey} 删除失败，保留记录待下一轮重试")]
        public static partial void RecycleObjectDeleteFailed(ILogger logger, Exception exception, long id,
            string objectKey);
    }
}
