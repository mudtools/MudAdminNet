using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.System;

/// <summary>技能包启用/停用入参。</summary>
public sealed record AiSkillPackageStatusBo(long[] Ids, string Status);

/// <summary>上传技能包 ZIP（PRD-23 §3.5：POST /ai/skill/upload）。</summary>
public sealed record UploadAiSkillPackageCommand(string OriginalName, string? ContentType, byte[] Content)
    : ICommand<AiSkillUploadResult>;

/// <summary>启用 / 停用技能包；停用即从工具目录消失。</summary>
public sealed record SetAiSkillPackageStatusCommand(long[] Ids, string Status) : ICommand<object?>;

/// <summary>删除技能包（逻辑删除；被智能体引用时拒绝）。</summary>
public sealed record DeleteAiSkillPackageCommand(long[] Ids) : ICommand<object?>;

/// <summary>
/// 技能包列表（管理端）；<paramref name="Name"/> 为模糊匹配，状态与时间区间可选。
/// </summary>
public sealed record GetAiSkillPackageListQuery(
    string? Name,
    string? Status,
    DateTime? BeginTime,
    DateTime? EndTime) : IQuery<IReadOnlyList<AiSkillPackageVo>>;

/// <summary>技能包详情。</summary>
public sealed record GetAiSkillPackageQuery(long Id) : IQuery<AiSkillPackageVo?>;

/// <summary>
/// 技能包管理用例：ZIP 安全校验 → OSS 落字节 → 正文入表；启用/停用热插拔，删除前做引用保护。
/// </summary>
public static class SysAiSkillPackageHandlers
{
    public sealed class UploadHandler(
        ISysAiSkillPackageRepository repository,
        IOssProviderResolver ossResolver,
        ISysOssRepository ossRepository,
        ICurrentUser currentUser,
        IOptions<OssOptions> ossOptions,
        IOptionsMonitor<AiOptions> aiOptions,
        TimeProvider timeProvider) : ICommandHandler<UploadAiSkillPackageCommand, AiSkillUploadResult>
    {
        public async ValueTask<AiSkillUploadResult> Handle(UploadAiSkillPackageCommand command,
            CancellationToken cancellationToken)
        {
            var settings = aiOptions.CurrentValue.Skill;
            var (model, zipBytes) = await AiSkillZipValidator.ValidateAsync(
                new MemoryStream(command.Content, writable: false), command.Content.LongLength, settings,
                cancellationToken);

            if (await repository.ExistsByNameAsync(model.Name, null, cancellationToken))
            {
                throw new ServiceException($"技能包名称已存在：{model.Name}");
            }

            using var stream = new MemoryStream(zipBytes, writable: false);
            var uploaded = await SysOssUploader.UploadAsync(ossResolver, ossRepository, currentUser, timeProvider,
                ossOptions.Value, stream, zipBytes.LongLength, command.OriginalName, command.ContentType,
                cancellationToken, objectKeyPrefix: "ai-skill");
            var ossIdText = uploaded.OssId ?? throw new ServiceException("OSS 对象 ID 缺失");
            var ossId = long.Parse(ossIdText, global::System.Globalization.CultureInfo.InvariantCulture);

            var entity = SysAiSkillPackage.Create(model.Name, 1, model.Description, model.SkillMd,
                model.ResourceManifestJson, ossId, remark: null);
            await repository.AddAsync(entity, cancellationToken);
            return new AiSkillUploadResult(entity.Id, entity.Name, "技能包上传成功");
        }
    }

    public sealed class SetStatusHandler(ISysAiSkillPackageRepository repository)
        : ICommandHandler<SetAiSkillPackageStatusCommand, object?>
    {
        public async ValueTask<object?> Handle(SetAiSkillPackageStatusCommand command,
            CancellationToken cancellationToken)
        {
            var status = command.Status.Trim();
            if (status is not (SystemConstants.Normal or SystemConstants.Disable))
            {
                throw new ServiceException("技能包状态只能是启用或停用");
            }

            foreach (var id in command.Ids.Distinct())
            {
                var entity = await repository.GetForUpdateAsync(id, cancellationToken)
                              ?? throw new ServiceException($"技能包不存在：#{id}");
                if (status == SystemConstants.Disable)
                {
                    entity.Disable();
                }
                else
                {
                    entity.Enable();
                }
                if (!await repository.UpdateAsync(entity, cancellationToken))
                {
                    throw new ConcurrencyConflictException();
                }
            }
            return null;
        }
    }

    public sealed class DeleteHandler(ISysAiSkillPackageRepository repository, IAiAgentSkillStore skillStore)
        : ICommandHandler<DeleteAiSkillPackageCommand, object?>
    {
        public async ValueTask<object?> Handle(DeleteAiSkillPackageCommand command,
            CancellationToken cancellationToken)
        {
            foreach (var id in command.Ids.Distinct())
            {
                if (await skillStore.HasReferencesAsync(id, cancellationToken))
                {
                    throw new ServiceException($"技能包 #{id} 已被智能体引用，不能删除；请先在智能体编排中移除");
                }
                if (await repository.DeleteAsync(id, cancellationToken) == 0)
                {
                    throw new ServiceException($"技能包不存在或已删除：#{id}");
                }
            }
            return null;
        }
    }
}
