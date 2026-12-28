using System.Globalization;
using MudAdmin.Application.System;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Application.System;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.Application.System;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.Application.System;

/// <summary>新增智能体资产（草稿通过独立命令保存）。</summary>
public sealed record AddSysAiAgentCommand(SysAiAgentBo Body) : ICommand<object?>;

/// <summary>修改智能体展示信息与启停状态（强 Version CAS）。</summary>
public sealed record UpdateSysAiAgentCommand(SysAiAgentBo Body) : ICommand<object?>;

/// <summary>逻辑删除智能体；内置不可删，存在 Draft/Published 版本时拒绝。</summary>
public sealed record DeleteSysAiAgentCommand(long[] Ids, int[] Versions)
    : ICommand<object?>;

/// <summary>新增智能体并保存首个草稿。</summary>
public sealed record CreateSysAiAgentDraftCommand(SysAiAgentDraftBo Body)
    : ICommand<SysAiAgentDraftResult>;

/// <summary>修改现有智能体及其草稿。</summary>
public sealed record UpdateSysAiAgentDraftCommand(SysAiAgentDraftBo Body)
    : ICommand<SysAiAgentDraftResult>;

/// <summary>冻结提示词与配置并发布草稿；同事务归档旧已发布版本。</summary>
public sealed record PublishSysAiAgentCommand(long AgentId, long AgentVersionId, int Version)
    : ICommand<object?>;

/// <summary>从历史已发布/归档版本创建新草稿，不改变当前已发布版本。</summary>
public sealed record RollbackSysAiAgentCommand(long AgentId, long SourceVersionId, int AgentVersion)
    : ICommand<SysAiAgentDraftResult>;

/// <summary>显式归档当前已发布版本；归档后助手入口不可用。</summary>
public sealed record ArchiveSysAiAgentCommand(long AgentId, long AgentVersionId, int Version)
    : ICommand<object?>;

/// <summary>丢弃草稿；父智能体与草稿双 CAS，并同事务清理知识与 MCP 引用。</summary>
public sealed record DiscardSysAiAgentDraftCommand(long AgentId, long AgentVersionId, int Version)
    : ICommand<object?>;

public sealed class AddSysAiAgentCommandHandler(ISysAiAgentRepository repository)
    : ICommandHandler<AddSysAiAgentCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysAiAgentCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = SysAiAgent.Create(body.AgentKey, body.Name, body.Description, body.Status,
            visibleDomains: body.VisibleDomains, icon: body.Icon);
        if (await repository.ExistsByKeyAsync(entity.AgentKey, null, cancellationToken))
        {
            throw new ServiceException($"智能体标识'{entity.AgentKey}'已存在");
        }
        await repository.AddAsync(entity, cancellationToken);
        return entity.Id;
    }
}

public sealed class UpdateSysAiAgentCommandHandler(ISysAiAgentRepository repository)
    : ICommandHandler<UpdateSysAiAgentCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysAiAgentCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("智能体主键不能为空");
        }
        var entity = await repository.GetAsync(id, cancellationToken)
                     ?? throw new ServiceException("智能体不存在，无法修改");
        entity.MarkExpectedVersion(body.Version);
        entity.UpdateDetails(body.Name ?? entity.Name, body.Description ?? entity.Description,
            body.Status ?? entity.Status);
        entity.UpdateVisibleDomains(body.VisibleDomains);
        entity.UpdateIcon(body.Icon);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

public sealed class DeleteSysAiAgentCommandHandler(ISysAiAgentRepository repository,
    IAiAgentSubAgentStore subAgentStore)
    : ICommandHandler<DeleteSysAiAgentCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysAiAgentCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length != command.Versions.Length)
        {
            throw new ServiceException("智能体主键与版本数量不一致");
        }
        for (var i = 0; i < command.Ids.Length; i++)
        {
            var entity = await repository.GetAsync(command.Ids[i], cancellationToken);
            if (entity is null)
            {
                continue;
            }
            entity.EnsureCanDelete();
            if (await repository.HasReferencingVersionsAsync(entity.Id, cancellationToken))
            {
                throw new ServiceException("智能体存在草稿或已发布版本，不能删除");
            }
            // 被其它智能体引用为子智能体时先解引用，否则父运行时会指向已删资产
            if (await subAgentStore.HasReferencesAsync(entity.Id, cancellationToken))
            {
                throw new ServiceException("智能体已被其它智能体引用为子智能体，不能删除");
            }
            entity.MarkExpectedVersion(command.Versions[i]);
            if (!await repository.DeleteAsync(entity, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
        }
        return null;
    }
}

/// <summary>草稿保存：创建与更新分权，资产 CAS 与版本 CAS 分开，知识与 MCP 关系在同一事务内覆盖替换。</summary>
public sealed class SysAiAgentDraftCommandHandler(
    ISysAiAgentRepository repository,
    IAiAgentMcpStore mcpStore,
    IAiKnowledgeBindingAuthorizer knowledgeBindingAuthorizer,
    IAiAgentSubAgentStore subAgentStore,
    IAiAgentSkillStore skillStore)
    : ICommandHandler<CreateSysAiAgentDraftCommand, SysAiAgentDraftResult>,
        ICommandHandler<UpdateSysAiAgentDraftCommand, SysAiAgentDraftResult>
{
    public async ValueTask<SysAiAgentDraftResult> Handle(CreateSysAiAgentDraftCommand command,
        CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.AgentId.HasValue || body.AgentVersionId.HasValue)
        {
            throw new ServiceException("新增草稿不能指定现有智能体或版本");
        }

        var config = AiAgentConfigCodec.Parse(body);
        await EnsureKnowledgeBindingAsync(config.Knowledge?.Ids ?? [], cancellationToken);
        var serialized = AiAgentConfigCodec.SerializeDraft(config);
        var refs = AiAgentVersionRefs.From(config);
        var agent = SysAiAgent.Create(body.AgentKey, body.Name, body.Description, body.Status,
            visibleDomains: body.VisibleDomains, icon: body.Icon);
        if (await repository.ExistsByKeyAsync(agent.AgentKey, null, cancellationToken))
        {
            throw new ServiceException($"智能体标识'{agent.AgentKey}'已存在");
        }
        await repository.AddAsync(agent, cancellationToken);
        return await SaveVersionAsync(body, agent, null, serialized, refs, cancellationToken);
    }

    public async ValueTask<SysAiAgentDraftResult> Handle(UpdateSysAiAgentDraftCommand command,
        CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.AgentId is not { } agentId)
        {
            throw new ServiceException("修改草稿必须指定智能体主键");
        }

        var config = AiAgentConfigCodec.Parse(body);
        await EnsureKnowledgeBindingAsync(config.Knowledge?.Ids ?? [], cancellationToken);
        var agent = await repository.GetAsync(agentId, cancellationToken)
                     ?? throw new ServiceException("智能体不存在，无法保存草稿");
        var existingVersion = await ResolveUpdateSourceAsync(body, agent.Id, cancellationToken);
        var frozenPrompt = existingVersion is null
            ? null : AiAgentConfigCodec.GetFrozenPrompt(existingVersion.ConfigJson);
        var serialized = AiAgentConfigCodec.SerializeDraft(config, frozenPrompt);
        var refs = AiAgentVersionRefs.From(config);
        agent.MarkExpectedVersion(body.Version);
        agent.UpdateDetails(body.Name ?? agent.Name, body.Description ?? agent.Description,
            body.Status ?? agent.Status);
        agent.UpdateVisibleDomains(body.VisibleDomains);
        agent.UpdateIcon(body.Icon);
        if (!await repository.UpdateAsync(agent, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        var targetVersion = existingVersion?.Status == SysAiAgentVersion.Draft ? existingVersion : null;
        return await SaveVersionAsync(body, agent, targetVersion, serialized, refs, cancellationToken);
    }

    private async ValueTask<SysAiAgentVersion?> ResolveUpdateSourceAsync(SysAiAgentDraftBo body,
        long agentId, CancellationToken cancellationToken)
    {
        if (body.AgentVersionId is not { } versionId)
        {
            return await repository.GetDraftAsync(agentId, cancellationToken)
                   ?? await repository.GetPublishedAsync(agentId, cancellationToken);
        }

        var version = await repository.GetVersionAsync(versionId, cancellationToken)
                       ?? throw new ServiceException("智能体版本不存在");
        if (version.AgentId != agentId)
        {
            throw new ServiceException("智能体版本不属于当前智能体");
        }
        if (version.Status != SysAiAgentVersion.Draft)
        {
            throw new ServiceException("只有草稿版本可以修改配置");
        }
        return version;
    }

    private async Task EnsureKnowledgeBindingAsync(IReadOnlyCollection<long> knowledgeIds,
        CancellationToken cancellationToken)
    {
        if (knowledgeIds.Count == 0)
        {
            return;
        }
        await knowledgeBindingAuthorizer.EnsureCanBindAsync(knowledgeIds, cancellationToken);
    }

    private async ValueTask<SysAiAgentDraftResult> SaveVersionAsync(SysAiAgentDraftBo body, SysAiAgent agent,
        SysAiAgentVersion? version, (string Json, string Hash) serialized, AiAgentVersionRefs refs,
        CancellationToken cancellationToken)
    {
        if (version is null)
        {
            var versionNo = await repository.GetNextVersionNoAsync(agent.Id, cancellationToken);
            version = SysAiAgentVersion.CreateDraft(agent.Id, versionNo, serialized.Json, serialized.Hash);
            await repository.AddVersionAsync(version, cancellationToken);
        }
        else
        {
            if (body.DraftVersion.HasValue)
            {
                version.MarkExpectedVersion(body.DraftVersion);
            }
            version.UpdateDraft(serialized.Json, serialized.Hash);
            if (!await repository.UpdateVersionAsync(version, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
        }

        await repository.ReplaceKnowledgeRefsAsync(version.Id, refs.KnowledgeIds, cancellationToken);
        await mcpStore.ReplaceServerRefsAsync(version.Id,
            refs.McpServerIds.Select(id => long.Parse(id, CultureInfo.InvariantCulture)).ToArray(), cancellationToken);
        // 子智能体与技能引用与知识/MCP 同口径：关系表唯一真相，快照 JSON 不保存 ID
        await subAgentStore.ReplaceRefsAsync(version.Id, refs.SubAgentIds, cancellationToken);
        await skillStore.ReplaceRefsAsync(version.Id, refs.SkillVersionIds, cancellationToken);
        return new SysAiAgentDraftResult(agent.Id, version.Id, version.VersionNo);
    }
}

/// <summary>发布：重新读取提示词并冻结当前正文，校验模型存在、启用且为 Chat。</summary>
public sealed class PublishSysAiAgentCommandHandler(
    ISysAiAgentRepository repository,
    TimeProvider timeProvider,
    AiAgentPublishValidator publishValidator,
    IAiAgentSkillStore skillStore) : ICommandHandler<PublishSysAiAgentCommand, object?>
{
    public async ValueTask<object?> Handle(PublishSysAiAgentCommand command, CancellationToken cancellationToken)
    {
        var agent = await repository.GetAsync(command.AgentId, cancellationToken)
                     ?? throw new ServiceException("智能体不存在");
        var version = await repository.GetVersionAsync(command.AgentVersionId, cancellationToken)
                       ?? throw new ServiceException("智能体版本不存在");
        if (version.AgentId != agent.Id)
        {
            throw new ServiceException("智能体版本不属于当前智能体");
        }
        if (version.Status != SysAiAgentVersion.Draft)
        {
            throw new ServiceException("只有草稿版本可以发布");
        }
        version.MarkExpectedVersion(command.Version);

        var validation = await publishValidator.ValidateAsync(agent, version, cancellationToken);
        var blocking = validation.Check.Issues
            .Where(item => item.Level == AiAgentPublishIssueLevels.Blocking)
            .ToArray();
        if (blocking.Length > 0)
        {
            if (blocking.Any(item => item.Code == "prompt_version_conflict"))
            {
                throw new ConcurrencyConflictException(blocking[0].Message);
            }
            throw new ServiceException(blocking[0].Message);
        }
        var draft = validation.Draft;
        var promptSnapshot = validation.Prompt!;
        var model = validation.Model!;

        // 技能引用为「具体版本行 ID」，关系表是唯一真相：发布时把草稿声明的版本行 ID 落到当前发布版本，
        // 引用即冻结、不重绑到最新版；行不可变，运行期按该 ID 精确读取正文，故无需重新冻结内容。
        await skillStore.ReplaceRefsAsync(version.Id, draft.Skills?.SkillVersionIds ?? [], cancellationToken);

        var parameters = draft.Parameters ?? new AiAgentModelParameters();
        draft = draft with
        {
            Parameters = parameters with
            {
                Temperature = parameters.Temperature ?? model.Temperature,
                TopP = parameters.TopP ?? model.TopP,
                MaxOutputTokens = parameters.MaxOutputTokens ?? model.MaxOutputTokens
            }
        };
        var (json, hash) = AiAgentConfigCodec.Freeze(draft, promptSnapshot);
        version.UpdateDraft(json, hash);
        var publishedAt = timeProvider.GetUtcNow().UtcDateTime;
        version.Publish(publishedAt);
        var previous = await repository.GetPublishedAsync(agent.Id, cancellationToken);
        previous?.Archive();

        if (!await repository.PublishAsync(agent, version, previous, publishedAt, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

public sealed class RollbackSysAiAgentCommandHandler(
    ISysAiAgentRepository repository,
    IAiAgentMcpStore mcpStore,
    IAiKnowledgeBindingAuthorizer knowledgeBindingAuthorizer,
    IAiAgentSubAgentStore subAgentStore,
    IAiAgentSkillStore skillStore)
    : ICommandHandler<RollbackSysAiAgentCommand, SysAiAgentDraftResult>
{
    public async ValueTask<SysAiAgentDraftResult> Handle(RollbackSysAiAgentCommand command,
        CancellationToken cancellationToken)
    {
        var agent = await repository.GetAsync(command.AgentId, cancellationToken)
                     ?? throw new ServiceException("智能体不存在");
        var source = await repository.GetVersionAsync(command.SourceVersionId, cancellationToken)
                     ?? throw new ServiceException("回滚源版本不存在");
        if (source.AgentId != agent.Id)
        {
            throw new ServiceException("回滚源版本不属于当前智能体");
        }
        if (source.Status is not (SysAiAgentVersion.Published or SysAiAgentVersion.Archived))
        {
            throw new ServiceException("只能从已发布或已归档版本回滚");
        }
        if (await repository.GetDraftAsync(agent.Id, cancellationToken) is not null)
        {
            throw new ServiceException("智能体已有草稿，请先发布或丢弃草稿后再回滚");
        }

        var sourceKnowledgeIds = await repository.GetKnowledgeIdsAsync(source.Id, cancellationToken);
        if (sourceKnowledgeIds.Count > 0)
        {
            await knowledgeBindingAuthorizer.EnsureCanBindAsync(sourceKnowledgeIds, cancellationToken);
        }

        agent.MarkExpectedVersion(command.AgentVersion);
        if (!await repository.UpdateAsync(agent, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        var versionNo = await repository.GetNextVersionNoAsync(agent.Id, cancellationToken);
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, versionNo, source.ConfigJson, source.ConfigHash);
        await repository.AddVersionAsync(draft, cancellationToken);
        await repository.ReplaceKnowledgeRefsAsync(draft.Id, sourceKnowledgeIds, cancellationToken);
        await mcpStore.CopyServerRefsAsync(source.Id, draft.Id, cancellationToken);
        await subAgentStore.CopyRefsAsync(source.Id, draft.Id, cancellationToken);
        await skillStore.CopyRefsAsync(source.Id, draft.Id, cancellationToken);
        return new SysAiAgentDraftResult(agent.Id, draft.Id, draft.VersionNo);
    }
}

public sealed class ArchiveSysAiAgentCommandHandler(ISysAiAgentRepository repository)
    : ICommandHandler<ArchiveSysAiAgentCommand, object?>
{
    public async ValueTask<object?> Handle(ArchiveSysAiAgentCommand command, CancellationToken cancellationToken)
    {
        var agent = await repository.GetAsync(command.AgentId, cancellationToken)
                     ?? throw new ServiceException("智能体不存在");
        var version = await repository.GetVersionAsync(command.AgentVersionId, cancellationToken)
                     ?? throw new ServiceException("智能体版本不存在");
        if (version.AgentId != agent.Id)
        {
            throw new ServiceException("智能体版本不属于当前智能体");
        }
        if (version.Status != SysAiAgentVersion.Published)
        {
            throw new ServiceException("只有已发布版本可以归档");
        }

        version.MarkExpectedVersion(command.Version);
        version.Archive();
        if (!await repository.ArchiveAsync(agent, version, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

public sealed class DiscardSysAiAgentDraftCommandHandler(ISysAiAgentRepository repository, IAiAgentMcpStore mcpStore,
    IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore skillStore)
    : ICommandHandler<DiscardSysAiAgentDraftCommand, object?>
{
    public async ValueTask<object?> Handle(DiscardSysAiAgentDraftCommand command, CancellationToken cancellationToken)
    {
        var agent = await repository.GetAsync(command.AgentId, cancellationToken)
                     ?? throw new ServiceException("智能体不存在");
        var version = await repository.GetVersionAsync(command.AgentVersionId, cancellationToken)
                       ?? throw new ServiceException("智能体版本不存在");
        if (version.AgentId != agent.Id)
        {
            throw new ServiceException("智能体版本不属于当前智能体");
        }
        if (version.Status != SysAiAgentVersion.Draft)
        {
            throw new ServiceException("只有草稿版本可以丢弃");
        }

        version.MarkExpectedVersion(command.Version);
        await mcpStore.ReplaceServerRefsAsync(version.Id, [], cancellationToken);
        await subAgentStore.ReplaceRefsAsync(version.Id, [], cancellationToken);
        await skillStore.ReplaceRefsAsync(version.Id, [], cancellationToken);
        if (!await repository.DiscardDraftAsync(agent, version, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}
