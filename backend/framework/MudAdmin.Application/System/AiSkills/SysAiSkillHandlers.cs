using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.System;

/// <summary>
/// 技能管理用例：
/// <list type="bullet">
/// <item>上传：同名同内容幂等，同名不同内容升版；名称永久保留（含已删除墓碑）；</item>
/// <item>编辑/回滚：生成递增新版本、重建 ZIP 并复跑校验器、OSS 补偿与目录缓存失效；</item>
/// <item>启停/删除技能/删除历史版本：活动引用（草稿 + 已发布）保护，最新版本禁删；</item>
/// <item>回收：宽限期后清理 OSS 字节与 <c>sys_oss</c> 记录，<c>recycle_time</c> 出队。</item>
/// </list>
/// </summary>
public static partial class SysAiSkillHandlers
{
    internal static void ApplySkillStatus(SysAiSkill skill, string status)
    {
        if (status == SystemConstants.Disable)
        {
            skill.Disable();
        }
        else
        {
            skill.Enable();
        }
    }

    public static AiSkillVersionDetailVo ToVersionDetail(SysAiSkill skill, SysAiSkillVersion version,
        bool isLatest, int activeReferenceCount, AiSkillDependencyDiagnosticsDto? dependency = null)
        => new(version.Id, version.SkillId, skill.Name, version.VersionNo, version.Description, version.SkillMd,
            version.ZipSizeBytes, version.ZipSha256, version.Remark, version.Source,
            version.CreateTime ?? DateTime.MinValue, version.CreateBy, isLatest, activeReferenceCount,
            version.GetResources().Select(resource =>
                new AiSkillResourceSummary(resource.Path, resource.Bytes, resource.Summary)).ToArray(),
            AiSkillMetadataMapper.ToDto(version.GetMetadata()), dependency);

    public sealed class UploadHandler(
        IOptionsMonitor<AiOptions> aiOptions,
        AiSkillVersionPublisher publisher) : ICommandHandler<UploadAiSkillCommand, AiSkillUploadResult>
    {
        public async ValueTask<AiSkillUploadResult> Handle(UploadAiSkillCommand command,
            CancellationToken cancellationToken)
        {
            var settings = aiOptions.CurrentValue.Skill;
            AiSkillCommandRules.EnsureFeatureEnabled(settings);
            return await publisher.UploadAsync(settings, command.Content, command.ChangeNote,
                command.SetCompensation, cancellationToken);
        }
    }

    public sealed class CreateVersionHandler(
        IOptionsMonitor<AiOptions> aiOptions,
        AiSkillVersionPublisher publisher) : ICommandHandler<CreateAiSkillVersionCommand, AiSkillVersionDetailVo>
    {
        public async ValueTask<AiSkillVersionDetailVo> Handle(CreateAiSkillVersionCommand command,
            CancellationToken cancellationToken)
        {
            var settings = aiOptions.CurrentValue.Skill;
            AiSkillCommandRules.EnsureFeatureEnabled(settings);
            return await publisher.CreateVersionAsync(settings, command.SkillId, command.BaseVersionId,
                new AiSkillEditInput(command.Description, command.Content, command.Remark,
                    AiSkillMetadataMapper.ToDomain(command.Metadata)),
                command.SetCompensation, cancellationToken);
        }
    }

    public sealed class RollbackHandler(
        IOptionsMonitor<AiOptions> aiOptions,
        AiSkillVersionPublisher publisher) : ICommandHandler<RollbackAiSkillCommand, AiSkillVersionDetailVo>
    {
        public async ValueTask<AiSkillVersionDetailVo> Handle(RollbackAiSkillCommand command,
            CancellationToken cancellationToken)
        {
            var settings = aiOptions.CurrentValue.Skill;
            AiSkillCommandRules.EnsureFeatureEnabled(settings);
            return await publisher.RollbackAsync(settings,
                new AiSkillRollbackInput(command.SkillId, command.BaseVersionId, command.TargetVersionId,
                    command.Remark),
                command.SetCompensation, cancellationToken);
        }
    }

    public sealed class SetStatusHandler(
        ISysAiSkillRepository skillRepository,
        ISysAiSkillVersionRepository versionRepository,
        AiSkillReferenceGuard referenceGuard,
        IOptionsMonitor<AiOptions> aiOptions,
        IAiSkillCatalog catalog,
        ILogger<SetStatusHandler> logger) : ICommandHandler<SetAiSkillStatusCommand, object?>
    {
        public async ValueTask<object?> Handle(SetAiSkillStatusCommand command, CancellationToken cancellationToken)
        {
            AiSkillCommandRules.EnsureFeatureEnabled(aiOptions.CurrentValue.Skill);
            var status = command.Status.Trim();
            if (status is not (SystemConstants.Normal or SystemConstants.Disable))
            {
                throw new ServiceException("技能状态只能是启用或停用");
            }
            var enable = status == SystemConstants.Normal;
            var enabledNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in command.Ids.Distinct())
            {
                var skill = await skillRepository.GetForUpdateAsync(id, cancellationToken)
                            ?? throw new ServiceException($"技能不存在：#{id}");
                if (!enable)
                {
                    var versions = await versionRepository.ListBySkillIdAsync(id, cancellationToken);
                    await referenceGuard.GuardActiveReferencesAsync(
                        versions.Select(version => version.Id).ToArray(), "停用", cancellationToken);
                }
                ApplySkillStatus(skill, status);
                if (!await skillRepository.UpdateAsync(skill, cancellationToken))
                {
                    throw new ConcurrencyConflictException();
                }
                if (enable)
                {
                    enabledNames.Add(skill.Name);
                }
                await catalog.InvalidateAsync(cancellationToken);
            }

            // 启用时提示用途重叠（只提示不阻断），避免同类技能同时挂载互相干扰
            if (enable && enabledNames.Count > 0)
            {
                await LogEnableConflictsAsync(enabledNames, cancellationToken);
            }
            return null;
        }

        /// <summary>启用后对本轮启用集合与全量启用目录做冲突检测，仅告警。</summary>
        private async Task LogEnableConflictsAsync(HashSet<string> enabledNames,
            CancellationToken cancellationToken)
        {
            var skills = await catalog.ListEnabledAsync(cancellationToken);
            var names = skills.Select(skill => skill.Name).ToList();
            var metadatas = skills.Select(skill => AiSkillMetadataMapper.ToDomain(skill.Metadata)).ToList();
            foreach (var conflict in AiSkillConflictDetector.FindConflicts(metadatas, names))
            {
                if (enabledNames.Contains(conflict.LeftName) || enabledNames.Contains(conflict.RightName))
                {
                    Log.LogEnabledSkillConflict(logger, conflict.LeftName, conflict.RightName, conflict.Reason);
                }
            }
        }
    }

    public sealed class DeleteSkillHandler(
        ISysAiSkillRepository skillRepository,
        ISysAiSkillVersionRepository versionRepository,
        AiSkillReferenceGuard referenceGuard,
        IOptionsMonitor<AiOptions> aiOptions,
        TimeProvider timeProvider,
        IAiSkillCatalog catalog) : ICommandHandler<DeleteAiSkillCommand, object?>
    {
        public async ValueTask<object?> Handle(DeleteAiSkillCommand command, CancellationToken cancellationToken)
        {
            AiSkillCommandRules.EnsureFeatureEnabled(aiOptions.CurrentValue.Skill);
            foreach (var id in command.Ids.Distinct())
            {
                var skill = await skillRepository.GetForUpdateAsync(id, cancellationToken)
                            ?? throw new ServiceException($"技能不存在：#{id}");
                var versions = await versionRepository.ListBySkillIdAsync(id, cancellationToken);
                await referenceGuard.GuardActiveReferencesAsync(
                    versions.Select(version => version.Id).ToArray(), "删除", cancellationToken);
                var now = timeProvider.GetUtcNow().UtcDateTime;
                skill.SoftDelete(now);
                if (await skillRepository.SoftDeleteAsync(skill, cancellationToken) == 0)
                {
                    throw new ConcurrencyConflictException();
                }
                await skillRepository.SoftDeleteVersionsAsync(id, now, cancellationToken);
                await catalog.InvalidateAsync(cancellationToken);
            }
            return null;
        }
    }

    public sealed class DeleteVersionHandler(
        ISysAiSkillRepository skillRepository,
        ISysAiSkillVersionRepository versionRepository,
        AiSkillReferenceGuard referenceGuard,
        IOptionsMonitor<AiOptions> aiOptions,
        TimeProvider timeProvider,
        IAiSkillCatalog catalog) : ICommandHandler<DeleteAiSkillVersionCommand, object?>
    {
        public async ValueTask<object?> Handle(DeleteAiSkillVersionCommand command,
            CancellationToken cancellationToken)
        {
            AiSkillCommandRules.EnsureFeatureEnabled(aiOptions.CurrentValue.Skill);
            foreach (var id in command.VersionIds.Distinct())
            {
                var version = await versionRepository.GetForUpdateAsync(id, cancellationToken)
                              ?? throw new ServiceException($"技能版本不存在：#{id}");
                var skill = await skillRepository.GetAsync(version.SkillId, cancellationToken)
                            ?? throw new ServiceException("技能不存在或已删除");
                var latest = await versionRepository.GetLatestAsync(version.SkillId, cancellationToken);
                if (latest is null || latest.Id == version.Id)
                {
                    throw new ServiceException(
                        $"v{version.VersionNo} 是技能「{skill.Name}」的最新版本，不可删除；如需淘汰请回滚或发布新版本");
                }
                await referenceGuard.GuardActiveReferencesAsync([version.Id], "删除", cancellationToken);
                version.SoftDelete(timeProvider.GetUtcNow().UtcDateTime);
                if (await versionRepository.SoftDeleteAsync(version, cancellationToken) == 0)
                {
                    throw new ConcurrencyConflictException();
                }
                await catalog.InvalidateAsync(cancellationToken);
            }
            return null;
        }
    }

    public sealed class RecycleStorageHandler(
        ISysAiSkillVersionRepository versionRepository,
        ISysOssRepository ossRepository,
        IOssProviderResolver ossResolver,
        AiSkillReferenceGuard referenceGuard,
        IOptionsMonitor<RetentionOptions> retention,
        TimeProvider timeProvider,
        ILogger<RecycleStorageHandler> logger)
        : ICommandHandler<RecycleAiSkillStorageCommand, AiSkillRecycleResult>
    {
        public async ValueTask<AiSkillRecycleResult> Handle(RecycleAiSkillStorageCommand command,
            CancellationToken cancellationToken)
        {
            var graceDays = retention.CurrentValue.SkillGraceDays;
            if (graceDays <= 0)
            {
                return new AiSkillRecycleResult(0, 0, 0);
            }

            var batchSize = Math.Max(1, command.BatchSize);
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
    }

    internal static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "已回收技能版本存储 {Recycled} 个（跳过仍被引用 {SkippedReferenced} 个，对象删除失败 {ObjectDeleteFailed} 个，截止 {Cutoff}）")]
        internal static partial void RecycleCompleted(ILogger logger, int recycled, int skippedReferenced,
            int objectDeleteFailed, DateTime cutoff);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能 #{SkillId} 的版本 v{VersionNo}（版本 #{Id}）已被智能体引用，跳过存储回收")]
        internal static partial void RecycleSkippedReferenced(ILogger logger, long id, long skillId, int versionNo);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能版本 #{Id} 的存储对象 {ObjectKey} 删除失败，保留记录待下一轮重试")]
        internal static partial void RecycleObjectDeleteFailed(ILogger logger, Exception exception, long id,
            string objectKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "启用技能「{LeftName}」与已启用的「{RightName}」用途重叠：{Reason}")]
        internal static partial void LogEnabledSkillConflict(ILogger logger, string leftName, string rightName,
            string reason);
    }
}
