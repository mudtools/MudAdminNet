using System.Globalization;
using System.Security.Cryptography;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Application.System;

/// <summary>技能启停入参（状态只在技能资产层）。</summary>
public sealed record AiSkillStatusBo(long[] Ids, string Status);

/// <summary>在线编辑 SKILL.md 入参（基于当前最新版本生成新版本）。</summary>
public sealed record AiSkillEditBo(long BaseVersionId, string Description, string Content, string? Remark = null);

/// <summary>回滚技能入参（把目标历史版本复制为当前最新版本之后的新版本）。</summary>
public sealed record AiSkillRollbackBo(long BaseVersionId, long TargetVersionId, string? Remark = null);

/// <summary>已绑定技能版本解析入参。</summary>
public sealed record AiSkillBindInfoBo(long[] VersionIds);

/// <summary>
/// 上传技能 ZIP：同名同内容幂等返回既有版本；同名不同内容在同一技能下升版。
/// ZIP 字节经 OSS 落库，事务回滚时由补偿清理对象。
/// </summary>
public sealed record UploadAiSkillCommand(string OriginalName, string? ContentType, byte[] Content,
    string? ChangeNote) : ICommand<AiSkillUploadResult>, ITransactionalCommand, ICompensatingCommand
{
    private Func<Task>? _compensation;

    public void SetCompensation(Func<Task> compensation) => _compensation = compensation;

    public async Task CompensateAsync(CancellationToken ct = default)
    {
        var compensation = Interlocked.Exchange(ref _compensation, null);
        if (compensation is not null)
        {
            await compensation();
        }
    }
}

/// <summary>在线编辑 SKILL.md：保留资源条目，重建 ZIP 并生成递增的新版本（来源 Edit）。</summary>
public sealed record CreateAiSkillVersionCommand(long SkillId, long BaseVersionId, string Description,
    string Content, string? Remark) : ICommand<AiSkillVersionDetailVo>, ITransactionalCommand, ICompensatingCommand
{
    private Func<Task>? _compensation;

    public void SetCompensation(Func<Task> compensation) => _compensation = compensation;

    public async Task CompensateAsync(CancellationToken ct = default)
    {
        var compensation = Interlocked.Exchange(ref _compensation, null);
        if (compensation is not null)
        {
            await compensation();
        }
    }
}

/// <summary>回滚（来源 Rollback）：读取目标版本 ZIP 字节重新上传为独立 OSS 对象并生成新版本。</summary>
public sealed record RollbackAiSkillCommand(long SkillId, long BaseVersionId, long TargetVersionId, string? Remark)
    : ICommand<AiSkillVersionDetailVo>, ITransactionalCommand, ICompensatingCommand
{
    private Func<Task>? _compensation;

    public void SetCompensation(Func<Task> compensation) => _compensation = compensation;

    public async Task CompensateAsync(CancellationToken ct = default)
    {
        var compensation = Interlocked.Exchange(ref _compensation, null);
        if (compensation is not null)
        {
            await compensation();
        }
    }
}

/// <summary>启用 / 停用技能资产；停用受活动引用保护，启用直接放行。</summary>
public sealed record SetAiSkillStatusCommand(long[] Ids, string Status) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除技能资产（逻辑删除资产与全部版本，活动引用保护；回收任务宽限后清理 OSS）。</summary>
public sealed record DeleteAiSkillCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除历史版本（仅非最新且无活动引用；逻辑删除并进入回收）。</summary>
public sealed record DeleteAiSkillVersionCommand(long[] VersionIds) : ICommand<object?>, ITransactionalCommand;

/// <summary>回收宽限期后的技能版本存储：对象删除失败保留记录与未回收标记，下一轮重试。</summary>
public sealed record RecycleAiSkillStorageCommand(int BatchSize = 100) : ICommand<AiSkillRecycleResult>;

/// <summary>回收结果：已回收 / 因仍被引用跳过 / 对象删除失败。</summary>
public sealed record AiSkillRecycleResult(int Recycled, int SkippedReferenced, int ObjectDeleteFailed);

/// <summary>技能列表（管理端，真分页）：行 = 技能资产 + 最新版本摘要。</summary>
public sealed record GetAiSkillListQuery(PageQuery Page, string? Name, string? Status,
    DateTime? BeginTime, DateTime? EndTime) : IQuery<PageResult<AiSkillVo>>;

/// <summary>技能详情（资产 + 最新版本摘要 + 真实版本数与活动引用数）。</summary>
public sealed record GetAiSkillQuery(long SkillId) : IQuery<AiSkillVo?>;

/// <summary>版本历史（技能下全部未删除版本，版本降序）。</summary>
public sealed record GetAiSkillVersionsQuery(long SkillId) : IQuery<IReadOnlyList<AiSkillVersionVo>>;

/// <summary>版本详情（含正文与资源明细）。</summary>
public sealed record GetAiSkillVersionDetailQuery(long VersionId) : IQuery<AiSkillVersionDetailVo>;

/// <summary>引用影响面（技能全部版本的全部引用，含归档）。</summary>
public sealed record GetAiSkillReferencesQuery(long SkillId) : IQuery<IReadOnlyList<AiSkillReferenceVo>>;

/// <summary>版本 ZIP 下载地址（presigned URL）。</summary>
public sealed record GetAiSkillDownloadUrlQuery(long VersionId, int? ExpireSeconds) : IQuery<string>;

/// <summary>单个文本资源内容预览。</summary>
public sealed record GetAiSkillResourceContentQuery(long VersionId, string Path) : IQuery<AiSkillResourceContentVo>;

/// <summary>按版本 ID 批量解析已绑定技能/最新版本/启停/删除状态。</summary>
public sealed record GetAiSkillBindInfoQuery(long[] VersionIds) : IQuery<IReadOnlyList<AiSkillBindInfoVo>>;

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
    internal static void EnsureFeatureEnabled(AiSkillOptions options)
    {
        if (!options.Enabled)
        {
            throw new ServiceException("技能功能未启用");
        }
    }

    internal static string NormalizeContent(string? content)
    {
        var normalized = (content ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (normalized.Length == 0)
        {
            throw new ServiceException("SKILL.md 正文不能为空");
        }
        if (normalized.Length > SysAiSkillVersion.MaxSkillMdChars)
        {
            throw new ServiceException($"SKILL.md 正文不能超过 {SysAiSkillVersion.MaxSkillMdChars} 个字符");
        }
        return normalized;
    }

    internal static string NormalizeDescription(string? description)
    {
        var normalized = (description ?? string.Empty).Trim();
        if (normalized.Length == 0)
        {
            throw new ServiceException("技能描述不能为空");
        }
        if (normalized.Contains('\n') || normalized.Contains('\r'))
        {
            throw new ServiceException("技能描述不能包含换行");
        }
        if (normalized.Length > SysAiSkillVersion.MaxDescriptionLength)
        {
            throw new ServiceException($"技能描述不能超过 {SysAiSkillVersion.MaxDescriptionLength} 个字符");
        }
        return normalized;
    }

    internal static string? NormalizeRemark(string? remark)
    {
        var normalized = string.IsNullOrWhiteSpace(remark) ? null : remark.Trim();
        if (normalized is { Length: > SysAiSkillVersion.MaxRemarkLength })
        {
            throw new ServiceException($"备注不能超过 {SysAiSkillVersion.MaxRemarkLength} 个字符");
        }
        return normalized;
    }

    internal static async Task EnsureCurrentBaseAsync(ISysAiSkillVersionRepository versionRepository,
        long skillId, long baseVersionId, CancellationToken ct)
    {
        var baseVersion = await versionRepository.GetForUpdateAsync(baseVersionId, ct)
                          ?? throw new ServiceException("基准版本不存在或已删除");
        if (baseVersion.SkillId != skillId)
        {
            throw new ServiceException("基准版本不属于该技能");
        }
        var latest = await versionRepository.GetLatestAsync(skillId, ct)
                     ?? throw new ServiceException("技能不存在可用版本");
        if (latest.Id != baseVersion.Id)
        {
            throw new ServiceException("技能已被更新，请刷新后重试");
        }
    }

    internal static async Task<byte[]> ReadZipBytesAsync(long zipOssId, ISysOssRepository ossRepository,
        IOssProviderResolver ossResolver, CancellationToken ct)
    {
        var oss = await ossRepository.GetAsync(zipOssId, ct)
                  ?? throw new ServiceException("技能源文件不存在或已被回收");
        var provider = await ossResolver.ResolveAsync(oss.Service, ct);
        var result = await provider.GetAsync(oss.FileName, ct);
        if (result.Content is null)
        {
            throw new ServiceException("读取技能源文件失败，请稍后重试");
        }
        return result.Content;
    }

    internal static async Task<long> UploadZipObjectAsync(byte[] zipBytes, string originalName,
        IOssProviderResolver ossResolver, ISysOssRepository ossRepository, ICurrentUser currentUser,
        TimeProvider timeProvider, OssOptions ossOptions, Action<Func<Task>> setCompensation,
        ILogger logger, CancellationToken ct)
    {
        using var stream = new MemoryStream(zipBytes, writable: false);
        var uploaded = await SysOssUploader.UploadAsync(ossResolver, ossRepository, currentUser, timeProvider,
            ossOptions, stream, zipBytes.LongLength, originalName, "application/zip", ct,
            objectKeyPrefix: "ai-skill", onCompensationFailure: (ex, _, _) => Log.CompensationFailed(logger, ex));
        setCompensation(async () =>
        {
            try
            {
                var provider = await ossResolver.ResolveAsync(uploaded.Service, CancellationToken.None);
                await provider.DeleteAsync(uploaded.ObjectKey!, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Log.CompensationFailed(logger, ex);
            }
        });
        var ossIdText = uploaded.OssId ?? throw new ServiceException("OSS 对象 ID 缺失");
        return long.Parse(ossIdText, CultureInfo.InvariantCulture);
    }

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
        bool isLatest, int activeReferenceCount)
        => new(version.Id, version.SkillId, skill.Name, version.VersionNo, version.Description, version.SkillMd,
            version.ZipSizeBytes, version.ZipSha256, version.Remark, version.Source,
            version.CreateTime ?? DateTime.MinValue, version.CreateBy, isLatest, activeReferenceCount,
            version.GetResources().Select(resource =>
                new AiSkillResourceSummary(resource.Path, resource.Bytes, resource.Summary)).ToArray());

    internal static async Task GuardActiveReferencesAsync(IAiAgentSkillStore skillStore,
        IReadOnlyCollection<long> skillVersionIds, string action, CancellationToken ct)
    {
        if (skillVersionIds.Count == 0)
        {
            return;
        }
        var references = await skillStore.ListActiveReferencesBySkillVersionIdsAsync(skillVersionIds, ct);
        if (references.Count == 0)
        {
            return;
        }
        var preview = string.Join("、", references
            .Select(reference => $"{reference.AgentName} v{reference.VersionNo}")
            .Distinct(StringComparer.Ordinal)
            .Take(3));
        if (references.Count > 3)
        {
            preview += " 等";
        }
        throw new ServiceException(
            $"技能已被 {references.Count} 个智能体版本引用（{preview}），不能{action}；请先在对应智能体的编排配置中移除");
    }

    public sealed class UploadHandler(
        ISysAiSkillRepository skillRepository,
        ISysAiSkillVersionRepository versionRepository,
        IOssProviderResolver ossResolver,
        ISysOssRepository ossRepository,
        ICurrentUser currentUser,
        IOptions<OssOptions> ossOptions,
        IOptionsMonitor<AiOptions> aiOptions,
        TimeProvider timeProvider,
        ILogger<UploadHandler> logger,
        IAiSkillCatalog catalog) : ICommandHandler<UploadAiSkillCommand, AiSkillUploadResult>
    {
        public async ValueTask<AiSkillUploadResult> Handle(UploadAiSkillCommand command,
            CancellationToken cancellationToken)
        {
            var settings = aiOptions.CurrentValue.Skill;
            EnsureFeatureEnabled(settings);
            var (model, zipBytes) = await AiSkillZipValidator.ValidateAsync(
                new MemoryStream(command.Content, writable: false), command.Content.LongLength, settings,
                cancellationToken);
            var remark = NormalizeRemark(command.ChangeNote);
            var sha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
            var name = model.Name;
            var skill = await skillRepository.GetByNameAsync(name, includeDeleted: true, cancellationToken);
            if (skill is not null && skill.DelFlag == "1")
            {
                throw new ServiceException($"技能名称已存在（已删除），名称不可复用：{name}");
            }

            var createdSkill = false;
            if (skill is not null)
            {
                var existing = await versionRepository.FindBySkillAndShaAsync(skill.Id, sha256, cancellationToken);
                if (existing is not null)
                {
                    return new AiSkillUploadResult(skill.Id, existing.Id, skill.Name, existing.VersionNo,
                        Created: false, $"内容与现有版本 v{existing.VersionNo} 一致，未创建新版本");
                }
            }
            else
            {
                skill = SysAiSkill.Create(name);
                try
                {
                    await skillRepository.AddAsync(skill, cancellationToken);
                    createdSkill = true;
                }
                catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
                {
                    throw new ServiceException("同名技能正在被并发上传，请刷新后重试");
                }
            }

            var versionNo = await versionRepository.GetNextVersionNoAsync(skill.Id, cancellationToken);
            var ossId = await UploadZipObjectAsync(zipBytes, $"{name}.zip", ossResolver, ossRepository,
                currentUser, timeProvider, ossOptions.Value, command.SetCompensation, logger, cancellationToken);
            var entity = SysAiSkillVersion.Create(skill.Id, versionNo, model.Description, model.SkillMd,
                model.ResourceManifestJson, ossId, sha256, zipBytes.LongLength, remark,
                AiSkillVersionSources.Upload);
            try
            {
                await versionRepository.AddAsync(entity, cancellationToken);
            }
            catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
            {
                throw new ServiceException("同名技能正在被并发上传，请刷新后重试");
            }
            if (!createdSkill && !await skillRepository.UpdateAsync(skill, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
            await catalog.InvalidateAsync(cancellationToken);
            var message = createdSkill
                ? $"技能上传成功（v{versionNo}）"
                : $"已创建技能新版本（v{versionNo}）";
            return new AiSkillUploadResult(skill.Id, entity.Id, skill.Name, versionNo, Created: true, message);
        }
    }

    public sealed class CreateVersionHandler(
        ISysAiSkillRepository skillRepository,
        ISysAiSkillVersionRepository versionRepository,
        IOssProviderResolver ossResolver,
        ISysOssRepository ossRepository,
        ICurrentUser currentUser,
        IOptions<OssOptions> ossOptions,
        IOptionsMonitor<AiOptions> aiOptions,
        TimeProvider timeProvider,
        ILogger<CreateVersionHandler> logger,
        IAiSkillCatalog catalog,
        IAiAgentSkillStore skillStore) : ICommandHandler<CreateAiSkillVersionCommand, AiSkillVersionDetailVo>
    {
        public async ValueTask<AiSkillVersionDetailVo> Handle(CreateAiSkillVersionCommand command,
            CancellationToken cancellationToken)
        {
            var settings = aiOptions.CurrentValue.Skill;
            EnsureFeatureEnabled(settings);
            var skill = await skillRepository.GetForUpdateAsync(command.SkillId, cancellationToken)
                        ?? throw new ServiceException("技能不存在或已删除");
            await EnsureCurrentBaseAsync(versionRepository, skill.Id, command.BaseVersionId, cancellationToken);
            var baseVersion = await versionRepository.GetAsync(command.BaseVersionId, cancellationToken)
                              ?? throw new ServiceException("基准版本不存在或已删除");

            var description = NormalizeDescription(command.Description);
            var content = NormalizeContent(command.Content);
            var remark = NormalizeRemark(command.Remark);
            if (string.Equals(description, baseVersion.Description, StringComparison.Ordinal)
                && string.Equals(content, baseVersion.SkillMd, StringComparison.Ordinal))
            {
                throw new ServiceException("内容未发生变化，未生成新版本");
            }

            var sourceZip = await ReadZipBytesAsync(baseVersion.ZipOssId, ossRepository, ossResolver,
                cancellationToken);
            var rebuiltZip = AiSkillZipValidator.RebuildZip(sourceZip, skill.Name, description, content, settings);
            var (rebuilt, validatedBytes) = await AiSkillZipValidator.ValidateAsync(
                new MemoryStream(rebuiltZip, writable: false), rebuiltZip.LongLength, settings, cancellationToken);
            if (!string.Equals(rebuilt.Name, skill.Name, StringComparison.Ordinal)
                || !string.Equals(rebuilt.Description, description, StringComparison.Ordinal)
                || !string.Equals(rebuilt.SkillMd, content, StringComparison.Ordinal))
            {
                throw new ServiceException("技能 ZIP 重建校验失败，请刷新后重试");
            }

            var sha256 = Convert.ToHexString(SHA256.HashData(validatedBytes)).ToLowerInvariant();
            var ossId = await UploadZipObjectAsync(validatedBytes, $"{skill.Name}.zip", ossResolver, ossRepository,
                currentUser, timeProvider, ossOptions.Value, command.SetCompensation, logger, cancellationToken);
            var versionNo = await versionRepository.GetNextVersionNoAsync(skill.Id, cancellationToken);
            var entity = SysAiSkillVersion.Create(skill.Id, versionNo, description, content,
                rebuilt.ResourceManifestJson, ossId, sha256, validatedBytes.LongLength, remark,
                AiSkillVersionSources.Edit);
            try
            {
                await versionRepository.AddAsync(entity, cancellationToken);
            }
            catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
            {
                throw new ServiceException("技能已被更新，请刷新后重试");
            }
            if (!await skillRepository.UpdateAsync(skill, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
            await catalog.InvalidateAsync(cancellationToken);
            var activeReferences = (await skillStore.ListActiveReferencesBySkillVersionIdsAsync(
                [entity.Id], cancellationToken)).Count;
            entity.CreateTime = timeProvider.GetUtcNow().UtcDateTime;
            return ToVersionDetail(skill, entity, isLatest: true, activeReferences);
        }
    }

    public sealed class RollbackHandler(
        ISysAiSkillRepository skillRepository,
        ISysAiSkillVersionRepository versionRepository,
        IOssProviderResolver ossResolver,
        ISysOssRepository ossRepository,
        ICurrentUser currentUser,
        IOptions<OssOptions> ossOptions,
        IOptionsMonitor<AiOptions> aiOptions,
        TimeProvider timeProvider,
        ILogger<RollbackHandler> logger,
        IAiSkillCatalog catalog,
        IAiAgentSkillStore skillStore) : ICommandHandler<RollbackAiSkillCommand, AiSkillVersionDetailVo>
    {
        public async ValueTask<AiSkillVersionDetailVo> Handle(RollbackAiSkillCommand command,
            CancellationToken cancellationToken)
        {
            var settings = aiOptions.CurrentValue.Skill;
            EnsureFeatureEnabled(settings);
            var skill = await skillRepository.GetForUpdateAsync(command.SkillId, cancellationToken)
                        ?? throw new ServiceException("技能不存在或已删除");
            await EnsureCurrentBaseAsync(versionRepository, skill.Id, command.BaseVersionId, cancellationToken);
            var target = await versionRepository.GetAsync(command.TargetVersionId, cancellationToken)
                         ?? throw new ServiceException("目标版本不存在或已删除");
            if (target.SkillId != skill.Id)
            {
                throw new ServiceException("目标版本不属于该技能");
            }
            var latest = await versionRepository.GetLatestAsync(skill.Id, cancellationToken);
            if (latest is not null && latest.Id == target.Id)
            {
                throw new ServiceException("目标版本已是当前最新版本，无需回滚");
            }

            var sourceZip = await ReadZipBytesAsync(target.ZipOssId, ossRepository, ossResolver, cancellationToken);
            var remark = NormalizeRemark(command.Remark) ?? $"回滚自 v{target.VersionNo}";
            var sha256 = Convert.ToHexString(SHA256.HashData(sourceZip)).ToLowerInvariant();
            var ossId = await UploadZipObjectAsync(sourceZip, $"{skill.Name}-v{target.VersionNo}.zip", ossResolver,
                ossRepository, currentUser, timeProvider, ossOptions.Value, command.SetCompensation, logger,
                cancellationToken);
            var versionNo = await versionRepository.GetNextVersionNoAsync(skill.Id, cancellationToken);
            var entity = SysAiSkillVersion.Create(skill.Id, versionNo, target.Description, target.SkillMd,
                target.ResourceManifestJson, ossId, sha256, sourceZip.LongLength, remark,
                AiSkillVersionSources.Rollback);
            try
            {
                await versionRepository.AddAsync(entity, cancellationToken);
            }
            catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
            {
                throw new ServiceException("技能已被更新，请刷新后重试");
            }
            if (!await skillRepository.UpdateAsync(skill, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
            await catalog.InvalidateAsync(cancellationToken);
            var activeReferences = (await skillStore.ListActiveReferencesBySkillVersionIdsAsync(
                [entity.Id], cancellationToken)).Count;
            entity.CreateTime = timeProvider.GetUtcNow().UtcDateTime;
            return ToVersionDetail(skill, entity, isLatest: true, activeReferences);
        }
    }

    public sealed class SetStatusHandler(
        ISysAiSkillRepository skillRepository,
        ISysAiSkillVersionRepository versionRepository,
        IAiAgentSkillStore skillStore,
        IOptionsMonitor<AiOptions> aiOptions,
        IAiSkillCatalog catalog) : ICommandHandler<SetAiSkillStatusCommand, object?>
    {
        public async ValueTask<object?> Handle(SetAiSkillStatusCommand command, CancellationToken cancellationToken)
        {
            EnsureFeatureEnabled(aiOptions.CurrentValue.Skill);
            var status = command.Status.Trim();
            if (status is not (SystemConstants.Normal or SystemConstants.Disable))
            {
                throw new ServiceException("技能状态只能是启用或停用");
            }
            var enable = status == SystemConstants.Normal;
            foreach (var id in command.Ids.Distinct())
            {
                var skill = await skillRepository.GetForUpdateAsync(id, cancellationToken)
                            ?? throw new ServiceException($"技能不存在：#{id}");
                if (!enable)
                {
                    var versions = await versionRepository.ListBySkillIdAsync(id, cancellationToken);
                    await GuardActiveReferencesAsync(skillStore, versions.Select(version => version.Id).ToArray(),
                        "停用", cancellationToken);
                }
                ApplySkillStatus(skill, status);
                if (!await skillRepository.UpdateAsync(skill, cancellationToken))
                {
                    throw new ConcurrencyConflictException();
                }
                await catalog.InvalidateAsync(cancellationToken);
            }
            return null;
        }
    }

    public sealed class DeleteSkillHandler(
        ISysAiSkillRepository skillRepository,
        ISysAiSkillVersionRepository versionRepository,
        IAiAgentSkillStore skillStore,
        IOptionsMonitor<AiOptions> aiOptions,
        TimeProvider timeProvider,
        IAiSkillCatalog catalog) : ICommandHandler<DeleteAiSkillCommand, object?>
    {
        public async ValueTask<object?> Handle(DeleteAiSkillCommand command, CancellationToken cancellationToken)
        {
            EnsureFeatureEnabled(aiOptions.CurrentValue.Skill);
            foreach (var id in command.Ids.Distinct())
            {
                var skill = await skillRepository.GetForUpdateAsync(id, cancellationToken)
                            ?? throw new ServiceException($"技能不存在：#{id}");
                var versions = await versionRepository.ListBySkillIdAsync(id, cancellationToken);
                await GuardActiveReferencesAsync(skillStore, versions.Select(version => version.Id).ToArray(),
                    "删除", cancellationToken);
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
        IAiAgentSkillStore skillStore,
        IOptionsMonitor<AiOptions> aiOptions,
        TimeProvider timeProvider,
        IAiSkillCatalog catalog) : ICommandHandler<DeleteAiSkillVersionCommand, object?>
    {
        public async ValueTask<object?> Handle(DeleteAiSkillVersionCommand command,
            CancellationToken cancellationToken)
        {
            EnsureFeatureEnabled(aiOptions.CurrentValue.Skill);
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
                await GuardActiveReferencesAsync(skillStore, [version.Id], "删除", cancellationToken);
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
        IAiAgentSkillStore skillStore,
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
                if (await skillStore.CountActiveReferencesAsync(row.Id, cancellationToken) > 0)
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
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能上传的 OSS 对象补偿删除失败，可能残留无主文件")]
        internal static partial void CompensationFailed(ILogger logger, Exception exception);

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
    }
}
