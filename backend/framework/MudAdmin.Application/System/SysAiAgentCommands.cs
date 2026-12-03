using System.Globalization;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>新增智能体资产（草稿通过独立命令保存）。</summary>
public sealed record AddSysAiAgentCommand(SysAiAgentBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改智能体展示信息与启停状态（强 Version CAS）。</summary>
public sealed record UpdateSysAiAgentCommand(SysAiAgentBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>逻辑删除智能体；内置不可删，存在 Draft/Published 版本时拒绝。</summary>
public sealed record DeleteSysAiAgentCommand(long[] Ids, int[] Versions)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>新增智能体并保存首个草稿。</summary>
public sealed record CreateSysAiAgentDraftCommand(SysAiAgentDraftBo Body)
    : ICommand<SysAiAgentDraftResult>, ITransactionalCommand;

/// <summary>修改现有智能体及其草稿。</summary>
public sealed record UpdateSysAiAgentDraftCommand(SysAiAgentDraftBo Body)
    : ICommand<SysAiAgentDraftResult>, ITransactionalCommand;

/// <summary>冻结提示词与配置并发布草稿；同事务归档旧已发布版本。</summary>
public sealed record PublishSysAiAgentCommand(long AgentId, long AgentVersionId, int Version)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>从历史已发布/归档版本创建新草稿，不改变当前已发布版本。</summary>
public sealed record RollbackSysAiAgentCommand(long AgentId, long SourceVersionId, int AgentVersion)
    : ICommand<SysAiAgentDraftResult>, ITransactionalCommand;

/// <summary>显式归档当前已发布版本；归档后助手入口不可用。</summary>
public sealed record ArchiveSysAiAgentCommand(long AgentId, long AgentVersionId, int Version)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>丢弃草稿；父智能体与草稿双 CAS，并同事务清理知识与 MCP 引用。</summary>
public sealed record DiscardSysAiAgentDraftCommand(long AgentId, long AgentVersionId, int Version)
    : ICommand<object?>, ITransactionalCommand;

public sealed class AddSysAiAgentCommandHandler(ISysAiAgentRepository repository)
    : ICommandHandler<AddSysAiAgentCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysAiAgentCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = SysAiAgent.Create(body.AgentKey, body.Name, body.Description, body.Status,
            visibleDomains: body.VisibleDomains);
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
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

public sealed class DeleteSysAiAgentCommandHandler(ISysAiAgentRepository repository)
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
public sealed class SysAiAgentDraftCommandHandler(ISysAiAgentRepository repository, IAiAgentMcpStore mcpStore)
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
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(config);
        var agent = SysAiAgent.Create(body.AgentKey, body.Name, body.Description, body.Status,
            visibleDomains: body.VisibleDomains);
        if (await repository.ExistsByKeyAsync(agent.AgentKey, null, cancellationToken))
        {
            throw new ServiceException($"智能体标识'{agent.AgentKey}'已存在");
        }
        await repository.AddAsync(agent, cancellationToken);
        return await SaveVersionAsync(body, agent, null, json, hash, config.Knowledge?.Ids ?? [],
            config.Skills?.McpServerIds ?? [], cancellationToken);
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
        var agent = await repository.GetAsync(agentId, cancellationToken)
                     ?? throw new ServiceException("智能体不存在，无法保存草稿");
        var existingVersion = await ResolveUpdateSourceAsync(body, agent.Id, cancellationToken);
        var frozenPrompt = existingVersion is null
            ? null : AiAgentConfigCodec.GetFrozenPrompt(existingVersion.ConfigJson);
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(config, frozenPrompt);
        agent.MarkExpectedVersion(body.Version);
        agent.UpdateDetails(body.Name ?? agent.Name, body.Description ?? agent.Description,
            body.Status ?? agent.Status);
        agent.UpdateVisibleDomains(body.VisibleDomains);
        if (!await repository.UpdateAsync(agent, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        var targetVersion = existingVersion?.Status == SysAiAgentVersion.Draft ? existingVersion : null;
        return await SaveVersionAsync(body, agent, targetVersion, json, hash, config.Knowledge?.Ids ?? [],
            config.Skills?.McpServerIds ?? [], cancellationToken);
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

    private async ValueTask<SysAiAgentDraftResult> SaveVersionAsync(SysAiAgentDraftBo body, SysAiAgent agent,
        SysAiAgentVersion? version, string json, string hash, IReadOnlyList<long> knowledgeIds,
        IReadOnlyList<string> mcpServerIds, CancellationToken cancellationToken)
    {
        if (version is null)
        {
            var versionNo = await repository.GetNextVersionNoAsync(agent.Id, cancellationToken);
            version = SysAiAgentVersion.CreateDraft(agent.Id, versionNo, json, hash);
            await repository.AddVersionAsync(version, cancellationToken);
        }
        else
        {
            if (body.DraftVersion.HasValue)
            {
                version.MarkExpectedVersion(body.DraftVersion);
            }
            version.UpdateDraft(json, hash);
            if (!await repository.UpdateVersionAsync(version, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
        }

        await repository.ReplaceKnowledgeRefsAsync(version.Id, knowledgeIds, cancellationToken);
        await mcpStore.ReplaceServerRefsAsync(version.Id,
            mcpServerIds.Select(id => long.Parse(id, CultureInfo.InvariantCulture)).ToArray(), cancellationToken);
        return new SysAiAgentDraftResult(agent.Id, version.Id, version.VersionNo);
    }
}

/// <summary>发布：重新读取提示词并冻结当前正文，校验模型存在、启用且为 Chat。</summary>
public sealed class PublishSysAiAgentCommandHandler(
    ISysAiAgentRepository repository,
    ISysAiPromptRepository promptRepository,
    IAiModelCatalog modelCatalog,
    TimeProvider timeProvider,
    IAiAgentMcpStore mcpStore,
    IAiKnowledgeCatalog? knowledgeCatalog = null,
    IAiMcpServerDirectory? mcpServerDirectory = null) : ICommandHandler<PublishSysAiAgentCommand, object?>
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

        var draft = AiAgentConfigCodec.Parse(new SysAiAgentDraftBo
        {
            ConfigJson = version.ConfigJson,
            KnowledgeIds = await repository.GetKnowledgeIdsAsync(version.Id, cancellationToken)
        });
        var frozenPrompt = AiAgentConfigCodec.GetFrozenPrompt(version.ConfigJson);
        AiAgentPromptSnapshot promptSnapshot;
        if (frozenPrompt is not null)
        {
            promptSnapshot = frozenPrompt;
        }
        else
        {
            var prompt = await promptRepository.GetByKeyAsync(draft.Prompt!.PromptKey, cancellationToken)
                         ?? throw new ServiceException($"提示词'{draft.Prompt.PromptKey}'不存在或已删除");
            if (draft.Prompt.Version is { } expectedPromptVersion && prompt.Version != expectedPromptVersion)
            {
                throw new ConcurrencyConflictException("提示词版本已更新，请刷新后重试");
            }
            promptSnapshot = new AiAgentPromptSnapshot(prompt.PromptKey, prompt.Version ?? 1, prompt.Content);
        }

        var model = await modelCatalog.FindAsync(draft.ModelKey, cancellationToken);
        if (model is null || !model.Enabled)
        {
            throw new ServiceException($"模型'{draft.ModelKey}'不存在或未启用");
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Chat, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("智能体只能使用 Chat 类型模型");
        }
        var knowledgeIds = draft.Knowledge?.Ids ?? [];
        if (knowledgeIds.Count > 0 && knowledgeCatalog is null)
        {
            throw new ServiceException("知识库模块未启用，无法发布绑定了知识库的智能体");
        }
        var unavailableKnowledgeIds = knowledgeCatalog is null
            ? []
            : await knowledgeCatalog.FindUnavailableAsync(knowledgeIds, cancellationToken);
        if (unavailableKnowledgeIds.Count > 0)
        {
            throw new ServiceException($"知识库不存在或已停用：{string.Join("、", unavailableKnowledgeIds)}");
        }
        var mcpServerIds = (await mcpStore.GetServerIdsAsync(version.Id, cancellationToken)).ToArray();
        if (mcpServerIds.Length > 0 && mcpServerDirectory is null)
        {
            throw new ServiceException("MCP 服务模块未启用，无法发布绑定了 MCP 服务的智能体");
        }
        if (mcpServerDirectory is not null)
        {
            var enabledServerIds = (await mcpServerDirectory.ListEnabledAsync(cancellationToken))
                .Select(server => server.Id).ToHashSet();
            var unavailableMcpServerIds = mcpServerIds.Where(id => !enabledServerIds.Contains(id)).ToArray();
            if (unavailableMcpServerIds.Length > 0)
            {
                throw new ServiceException($"MCP 服务不存在或已停用：{string.Join("、", unavailableMcpServerIds)}");
            }
        }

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

public sealed class RollbackSysAiAgentCommandHandler(ISysAiAgentRepository repository, IAiAgentMcpStore mcpStore)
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

        agent.MarkExpectedVersion(command.AgentVersion);
        if (!await repository.UpdateAsync(agent, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        var versionNo = await repository.GetNextVersionNoAsync(agent.Id, cancellationToken);
        var draft = SysAiAgentVersion.CreateDraft(agent.Id, versionNo, source.ConfigJson, source.ConfigHash);
        await repository.AddVersionAsync(draft, cancellationToken);
        var knowledgeIds = await repository.GetKnowledgeIdsAsync(source.Id, cancellationToken);
        await repository.ReplaceKnowledgeRefsAsync(draft.Id, knowledgeIds, cancellationToken);
        await mcpStore.CopyServerRefsAsync(source.Id, draft.Id, cancellationToken);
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

public sealed class DiscardSysAiAgentDraftCommandHandler(ISysAiAgentRepository repository, IAiAgentMcpStore mcpStore)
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
        if (!await repository.DiscardDraftAsync(agent, version, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}
