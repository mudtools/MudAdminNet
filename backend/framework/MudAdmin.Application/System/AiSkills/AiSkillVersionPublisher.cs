using System.Security.Cryptography;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Application.System;

/// <summary>在线编辑入参：基于基准版本生成新版本；元数据为空表示继承基准版本。</summary>
public sealed record AiSkillEditInput(string Description, string Content, string? Remark,
    AiSkillMetadata? Metadata = null);

/// <summary>回滚入参：把目标历史版本复制为当前最新版本之后的新版本。</summary>
public sealed record AiSkillRollbackInput(long SkillId, long BaseVersionId, long TargetVersionId,
    string? Remark);

/// <summary>技能上传 / 编辑 / 回滚的共享编排：校验、ZIP 重建、OSS 上传补偿、版本 CAS 与目录失效。</summary>
public sealed class AiSkillVersionPublisher(
    ISysAiSkillRepository skillRepository,
    ISysAiSkillVersionRepository versionRepository,
    AiSkillPackageStore packageStore,
    IAiSkillCatalog catalog,
    AiSkillReferenceGuard referenceGuard,
    AiSkillDependencyValidator dependencyValidator,
    TimeProvider timeProvider)
{
    public async Task<AiSkillUploadResult> UploadAsync(AiSkillOptions settings, byte[] content, string? changeNote,
        Action<Func<Task>> setCompensation, CancellationToken ct)
    {
        var (model, zipBytes) = await AiSkillZipValidator.ValidateAsync(
            new MemoryStream(content, writable: false), content.LongLength, settings, ct);
        await dependencyValidator.ValidateAsync(model.Metadata, ct: ct);
        var remark = AiSkillCommandRules.NormalizeRemark(changeNote);
        var sha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
        var name = model.Name;
        var skill = await skillRepository.GetByNameAsync(name, includeDeleted: true, ct);
        if (skill is not null && skill.DelFlag == "1")
        {
            throw new ServiceException($"技能名称已存在（已删除），名称不可复用：{name}");
        }

        var createdSkill = false;
        if (skill is not null)
        {
            var existing = await versionRepository.FindBySkillAndShaAsync(skill.Id, sha256, ct);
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
                await skillRepository.AddAsync(skill, ct);
                createdSkill = true;
            }
            catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
            {
                throw new ServiceException("同名技能正在被并发上传，请刷新后重试");
            }
        }

        var versionNo = await versionRepository.GetNextVersionNoAsync(skill.Id, ct);
        var ossId = await packageStore.UploadAsync(new AiSkillPackageUpload(zipBytes, $"{name}.zip"),
            setCompensation, ct);
        var entity = SysAiSkillVersion.Create(skill.Id, versionNo, model.Description, model.SkillMd,
            model.ResourceManifestJson, ossId, sha256, zipBytes.LongLength, remark, AiSkillVersionSources.Upload,
            model.Metadata.Serialize());
        try
        {
            await versionRepository.AddAsync(entity, ct);
        }
        catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
        {
            throw new ServiceException("同名技能正在被并发上传，请刷新后重试");
        }
        if (!createdSkill && !await skillRepository.UpdateAsync(skill, ct))
        {
            throw new ConcurrencyConflictException();
        }
        await catalog.InvalidateAsync(ct);
        var message = createdSkill
            ? $"技能上传成功（v{versionNo}）"
            : $"已创建技能新版本（v{versionNo}）";
        return new AiSkillUploadResult(skill.Id, entity.Id, skill.Name, versionNo, Created: true, message);
    }

    public async Task<AiSkillVersionDetailVo> CreateVersionAsync(AiSkillOptions settings, long skillId,
        long baseVersionId, AiSkillEditInput edit, Action<Func<Task>> setCompensation, CancellationToken ct)
    {
        var skill = await skillRepository.GetForUpdateAsync(skillId, ct)
                    ?? throw new ServiceException("技能不存在或已删除");
        await AiSkillCommandRules.EnsureCurrentBaseAsync(versionRepository, skill.Id, baseVersionId, ct);
        var baseVersion = await versionRepository.GetAsync(baseVersionId, ct)
                          ?? throw new ServiceException("基准版本不存在或已删除");

        var normalizedDescription = AiSkillCommandRules.NormalizeDescription(edit.Description);
        var normalizedContent = AiSkillCommandRules.NormalizeContent(edit.Content);
        var normalizedRemark = AiSkillCommandRules.NormalizeRemark(edit.Remark);
        // 元数据以新入参为准；未声明时继承基准版本，保证编辑只改正文不丢声明
        var metadata = edit.Metadata ?? baseVersion.GetMetadata();
        var metadataJson = metadata.Serialize();
        if (string.Equals(normalizedDescription, baseVersion.Description, StringComparison.Ordinal)
            && string.Equals(normalizedContent, baseVersion.SkillMd, StringComparison.Ordinal)
            && string.Equals(metadataJson, baseVersion.MetadataJson, StringComparison.Ordinal))
        {
            throw new ServiceException("内容未发生变化，未生成新版本");
        }

        // 依赖存在性按最终采用的元数据统一裁决（工具键 / 权限码 / MCP 服务），先校验再重建与上传
        await dependencyValidator.ValidateAsync(metadata, ct: ct);

        var sourceZip = await packageStore.ReadZipAsync(baseVersion.ZipOssId, ct);
        var rebuiltZip = AiSkillZipValidator.RebuildZip(sourceZip, skill.Name, normalizedDescription,
            normalizedContent, settings, metadata);
        var (rebuilt, validatedBytes) = await AiSkillZipValidator.ValidateAsync(
            new MemoryStream(rebuiltZip, writable: false), rebuiltZip.LongLength, settings, ct);
        if (!string.Equals(rebuilt.Name, skill.Name, StringComparison.Ordinal)
            || !string.Equals(rebuilt.Description, normalizedDescription, StringComparison.Ordinal)
            || !string.Equals(rebuilt.SkillMd, normalizedContent, StringComparison.Ordinal))
        {
            throw new ServiceException("技能 ZIP 重建校验失败，请刷新后重试");
        }

        var sha256 = Convert.ToHexString(SHA256.HashData(validatedBytes)).ToLowerInvariant();
        var ossId = await packageStore.UploadAsync(
            new AiSkillPackageUpload(validatedBytes, $"{skill.Name}.zip"), setCompensation, ct);
        var versionNo = await versionRepository.GetNextVersionNoAsync(skill.Id, ct);
        var entity = SysAiSkillVersion.Create(skill.Id, versionNo, normalizedDescription, normalizedContent,
            rebuilt.ResourceManifestJson, ossId, sha256, validatedBytes.LongLength, normalizedRemark,
            AiSkillVersionSources.Edit, metadataJson);
        try
        {
            await versionRepository.AddAsync(entity, ct);
        }
        catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
        {
            throw new ServiceException("技能已被更新，请刷新后重试");
        }
        if (!await skillRepository.UpdateAsync(skill, ct))
        {
            throw new ConcurrencyConflictException();
        }
        await catalog.InvalidateAsync(ct);
        var activeReferences = await referenceGuard.CountActiveReferencesAsync(entity.Id, ct);
        entity.CreateTime = timeProvider.GetUtcNow().UtcDateTime;
        return SysAiSkillHandlers.ToVersionDetail(skill, entity, isLatest: true, activeReferences);
    }

    public async Task<AiSkillVersionDetailVo> RollbackAsync(AiSkillOptions settings, AiSkillRollbackInput input,
        Action<Func<Task>> setCompensation, CancellationToken ct)
    {
        var skillId = input.SkillId;
        var skill = await skillRepository.GetForUpdateAsync(skillId, ct)
                    ?? throw new ServiceException("技能不存在或已删除");
        await AiSkillCommandRules.EnsureCurrentBaseAsync(versionRepository, skill.Id, input.BaseVersionId, ct);
        var target = await versionRepository.GetAsync(input.TargetVersionId, ct)
                     ?? throw new ServiceException("目标版本不存在或已删除");
        if (target.SkillId != skill.Id)
        {
            throw new ServiceException("目标版本不属于该技能");
        }
        var latest = await versionRepository.GetLatestAsync(skill.Id, ct);
        if (latest is not null && latest.Id == target.Id)
        {
            throw new ServiceException("目标版本已是当前最新版本，无需回滚");
        }

        var sourceZip = await packageStore.ReadZipAsync(target.ZipOssId, ct);
        // 回滚等价于重新校验历史快照：复制元数据并按当前目录复核依赖（MCP 仅提示，不在回滚校验）
        var metadata = target.GetMetadata();
        await dependencyValidator.ValidateAsync(metadata, includeMcpCheck: false, ct: ct);
        var normalizedRemark = AiSkillCommandRules.NormalizeRemark(input.Remark) ?? $"回滚自 v{target.VersionNo}";
        var sha256 = Convert.ToHexString(SHA256.HashData(sourceZip)).ToLowerInvariant();
        var ossId = await packageStore.UploadAsync(
            new AiSkillPackageUpload(sourceZip, $"{skill.Name}-v{target.VersionNo}.zip"), setCompensation, ct);
        var versionNo = await versionRepository.GetNextVersionNoAsync(skill.Id, ct);
        var entity = SysAiSkillVersion.Create(skill.Id, versionNo, target.Description, target.SkillMd,
            target.ResourceManifestJson, ossId, sha256, sourceZip.LongLength, normalizedRemark,
            AiSkillVersionSources.Rollback, metadata.Serialize());
        try
        {
            await versionRepository.AddAsync(entity, ct);
        }
        catch (Exception ex) when (DbErrorUtils.IsUniqueViolation(ex))
        {
            throw new ServiceException("技能已被更新，请刷新后重试");
        }
        if (!await skillRepository.UpdateAsync(skill, ct))
        {
            throw new ConcurrencyConflictException();
        }
        await catalog.InvalidateAsync(ct);
        var activeReferences = await referenceGuard.CountActiveReferencesAsync(entity.Id, ct);
        entity.CreateTime = timeProvider.GetUtcNow().UtcDateTime;
        return SysAiSkillHandlers.ToVersionDetail(skill, entity, isLatest: true, activeReferences);
    }
}
