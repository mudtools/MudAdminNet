using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>新增提示词（PromptKey 全局唯一）。</summary>
public sealed record AddSysAiPromptCommand(SysAiPromptBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改提示词（名称/正文/备注，强 Version CAS）。</summary>
public sealed record UpdateSysAiPromptCommand(SysAiPromptBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量逻辑删除提示词（逐行强 Version CAS；有草稿引用则整批拒绝）。</summary>
public sealed record DeleteSysAiPromptCommand(long[] Ids, int[] Versions)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 回滚到历史版本：把历史正文作为一次<b>新编辑</b>提交（版本号继续 +1，历史永不删改）。
/// 只回滚正文，名称与备注保留当前值，避免"回滚正文顺带改了名字"的意外。
/// </summary>
public sealed record RollbackSysAiPromptCommand(long Id, int Version, int? ExpectedVersion)
    : ICommand<object?>, ITransactionalCommand;

public sealed class AddSysAiPromptCommandHandler(
    ISysAiPromptRepository repository,
    ISysAiPromptVersionRepository versionRepository)
    : ICommandHandler<AddSysAiPromptCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysAiPromptCommand command, CancellationToken cancellationToken)
    {
        var entity = SysAiPrompt.Create(command.Body.PromptKey, command.Body.Name, command.Body.Content,
            command.Body.Remark);
        PromptTemplate.EnsureSlotVariables(entity.PromptKey, command.Body.Content);
        if (await repository.ExistsByKeyAsync(entity.PromptKey, null, cancellationToken))
        {
            throw new ServiceException($"提示词标识'{entity.PromptKey}'已存在");
        }
        await repository.AddAsync(entity, cancellationToken);
        await versionRepository.AddAsync(
            SysAiPromptVersion.Create(entity.Id, entity.Version ?? 1, entity.Name, entity.Content, entity.Remark),
            cancellationToken);
        return entity.Id;
    }
}

public sealed class UpdateSysAiPromptCommandHandler(
    ISysAiPromptRepository repository,
    ISysAiPromptVersionRepository versionRepository)
    : ICommandHandler<UpdateSysAiPromptCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysAiPromptCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("提示词主键不能为空");
        }
        var entity = await repository.GetAsync(id, cancellationToken)
                     ?? throw new ServiceException("提示词不存在，无法修改");
        PromptTemplate.EnsureSlotVariables(entity.PromptKey, body.Content);

        // 更新前快照：首次改版（无任何历史行）时用它补齐旧版本，避免历史从 v2 开始留下空洞
        var previous = SysAiPromptVersion.Create(entity.Id, entity.Version ?? 1, entity.Name, entity.Content,
            entity.Remark);

        entity.MarkExpectedVersion(body.Version);
        entity.UpdateDetails(body.Name, body.Content, body.Remark);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        // 历史与主表同事务：正文变了却"历史没记"是治理上最不可接受的形态
        if (!await versionRepository.ExistsAnyAsync(entity.Id, cancellationToken))
        {
            await versionRepository.AddAsync(previous, cancellationToken);
        }
        await versionRepository.AddAsync(
            SysAiPromptVersion.Create(entity.Id, entity.Version ?? 1, entity.Name, entity.Content, entity.Remark),
            cancellationToken);
        return null;
    }
}

/// <summary>
/// 批量删除：<b>先整批校验再删</b>（docs/需求说明-05-AI.md）——
/// 系统默认提示词（槽位 + 内置助手）一律拒绝：种子固定 ID + 只补缺，删除留下的墓碑会让重启补种冲突、
/// 且同名 key 无法重建；纠偏走编辑正文 / 恢复内置正文 / 熔断 / 回滚，不提供删除。
/// 草稿引用的提示词一旦删除，引用它的智能体要等到下次发布才报错，用户既不知原因也不知去改谁；
/// 已发布/归档快照已冻结正文，不构成拦截理由（I-7）。
/// </summary>
public sealed class DeleteSysAiPromptCommandHandler(
    ISysAiPromptRepository repository,
    IAiPromptReferenceReader referenceReader)
    : ICommandHandler<DeleteSysAiPromptCommand, object?>
{
    /// <summary>拦截消息里最多列出的提示词/智能体数量（保持消息可读）</summary>
    private const int MaxListedItems = 3;

    public async ValueTask<object?> Handle(DeleteSysAiPromptCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length != command.Versions.Length)
        {
            throw new ServiceException("提示词主键与版本数量不一致");
        }

        var entities = new List<SysAiPrompt>(command.Ids.Length);
        for (var i = 0; i < command.Ids.Length; i++)
        {
            var entity = await repository.GetAsync(command.Ids[i], cancellationToken);
            if (entity is not null)
            {
                entities.Add(entity);
                entity.MarkExpectedVersion(command.Versions[i]);
            }
        }

        if (entities.Count == 0)
        {
            return null;
        }

        EnsureNoSystemPrompts(entities);
        await EnsureNoDraftReferencesAsync(entities, cancellationToken);

        foreach (var entity in entities)
        {
            if (!await repository.DeleteAsync(entity, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
        }
        return null;
    }

    /// <summary>系统默认提示词不支持删除；批量时先整批拒绝，避免删一半失败。</summary>
    private static void EnsureNoSystemPrompts(IReadOnlyList<SysAiPrompt> entities)
    {
        var blocked = entities.Where(entity => AiSystemPrompts.IsSystemPrompt(entity.PromptKey)).ToArray();
        if (blocked.Length == 0)
        {
            return;
        }

        var names = string.Join("、", blocked.Take(MaxListedItems).Select(entity => $"「{entity.Name}」"));
        var suffix = blocked.Length > MaxListedItems ? $" 等 {blocked.Length} 条" : string.Empty;
        throw new ServiceException(
            $"系统默认提示词{names}{suffix}不支持删除；如需调整，请编辑正文或使用「恢复内置正文」。");
    }

    private async Task EnsureNoDraftReferencesAsync(IReadOnlyList<SysAiPrompt> entities,
        CancellationToken cancellationToken)
    {
        var summaries = await referenceReader.GetSummariesAsync(entities.Select(entity => entity.PromptKey).ToArray(),
            cancellationToken);
        var blocked = entities
            .Where(entity => summaries.TryGetValue(entity.PromptKey, out var summary) && summary.Draft > 0)
            .ToArray();
        if (blocked.Length == 0)
        {
            return;
        }

        var details = new List<string>(MaxListedItems);
        foreach (var entity in blocked.Take(MaxListedItems))
        {
            var summary = summaries[entity.PromptKey];
            var drafts = (await referenceReader.GetReferencesAsync(entity.PromptKey, cancellationToken))
                .Where(item => item.Scope == AiPromptReferenceScopes.Draft)
                .Take(5)
                .Select(item => item.AgentName)
                .ToArray();
            details.Add($"「{entity.Name}」被 {summary.Draft} 个智能体草稿引用"
                        + (drafts.Length == 0 ? string.Empty : $"（{string.Join("、", drafts)}）"));
        }

        var suffix = blocked.Length > MaxListedItems ? $"；另有 {blocked.Length - MaxListedItems} 条提示词同样被引用" : string.Empty;
        throw new ServiceException($"{string.Join("；", details)}{suffix}。请先在智能体中解除引用再删除。");
    }
}

public sealed class RollbackSysAiPromptCommandHandler(
    ISysAiPromptRepository repository,
    ISysAiPromptVersionRepository versionRepository)
    : ICommandHandler<RollbackSysAiPromptCommand, object?>
{
    public async ValueTask<object?> Handle(RollbackSysAiPromptCommand command, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("提示词不存在，无法回滚");
        var target = await versionRepository.GetAsync(command.Id, command.Version, cancellationToken)
                     ?? throw new ServiceException($"历史版本 v{command.Version} 不存在");
        if (target.Version == entity.Version)
        {
            throw new ServiceException($"当前已是 v{command.Version}，无需回滚");
        }
        if (AiPromptSlots.Find(entity.PromptKey) is { } slot
            && PromptTemplate.ValidateSlotVariables(slot, target.Content) is { } error)
        {
            throw new ServiceException($"v{command.Version} 的正文不满足槽位变量约束：{error}");
        }

        entity.MarkExpectedVersion(command.ExpectedVersion);
        entity.UpdateDetails(entity.Name, target.Content, entity.Remark);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        await versionRepository.AddAsync(
            SysAiPromptVersion.Create(entity.Id, entity.Version ?? 1, entity.Name, entity.Content, entity.Remark),
            cancellationToken);
        return null;
    }
}
