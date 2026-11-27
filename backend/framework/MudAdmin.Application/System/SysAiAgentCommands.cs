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

/// <summary>新增智能体并保存首个草稿，或更新现有智能体及其草稿。</summary>
public sealed record SaveSysAiAgentDraftCommand(SysAiAgentDraftBo Body)
    : ICommand<SysAiAgentDraftResult>, ITransactionalCommand;

/// <summary>冻结提示词与配置并发布草稿；同事务归档旧已发布版本。</summary>
public sealed record PublishSysAiAgentCommand(long AgentId, long AgentVersionId, int Version)
    : ICommand<object?>, ITransactionalCommand;

public sealed class AddSysAiAgentCommandHandler(ISysAiAgentRepository repository)
    : ICommandHandler<AddSysAiAgentCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysAiAgentCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = SysAiAgent.Create(body.AgentKey, body.Name, body.Description, body.Status);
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
        entity.UpdateDetails(body.Name, body.Description, body.Status);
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

/// <summary>草稿保存：资产 CAS 与版本 CAS 分开，知识关系在同一事务内覆盖替换。</summary>
public sealed class SaveSysAiAgentDraftCommandHandler(
    ISysAiAgentRepository repository) : ICommandHandler<SaveSysAiAgentDraftCommand, SysAiAgentDraftResult>
{
    public async ValueTask<SysAiAgentDraftResult> Handle(SaveSysAiAgentDraftCommand command,
        CancellationToken cancellationToken)
    {
        var body = command.Body;
        var config = AiAgentConfigCodec.Parse(body);
        var (json, hash) = AiAgentConfigCodec.SerializeDraft(config);
        var knowledgeIds = config.Knowledge?.Ids ?? [];

        SysAiAgent agent;
        if (body.AgentId is { } agentId)
        {
            agent = await repository.GetAsync(agentId, cancellationToken)
                     ?? throw new ServiceException("智能体不存在，无法保存草稿");
            agent.MarkExpectedVersion(body.Version);
            agent.UpdateDetails(body.Name ?? agent.Name, body.Description, body.Status);
            if (!await repository.UpdateAsync(agent, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
        }
        else
        {
            agent = SysAiAgent.Create(body.AgentKey, body.Name, body.Description, body.Status);
            if (await repository.ExistsByKeyAsync(agent.AgentKey, null, cancellationToken))
            {
                throw new ServiceException($"智能体标识'{agent.AgentKey}'已存在");
            }
            await repository.AddAsync(agent, cancellationToken);
        }

        SysAiAgentVersion? version;
        if (body.AgentVersionId is { } versionId)
        {
            version = await repository.GetVersionAsync(versionId, cancellationToken)
                       ?? throw new ServiceException("智能体版本不存在");
            if (version.AgentId != agent.Id)
            {
                throw new ServiceException("智能体版本不属于当前智能体");
            }
        }
        else
        {
            version = await repository.GetDraftAsync(agent.Id, cancellationToken);
        }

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
        return new SysAiAgentDraftResult(agent.Id, version.Id, version.VersionNo);
    }
}

/// <summary>发布：重新读取提示词并冻结当前正文，校验模型存在、启用且为 Chat。</summary>
public sealed class PublishSysAiAgentCommandHandler(
    ISysAiAgentRepository repository,
    ISysAiPromptRepository promptRepository,
    IAiModelCatalog modelCatalog,
    TimeProvider timeProvider,
    IAiKnowledgeCatalog? knowledgeCatalog = null) : ICommandHandler<PublishSysAiAgentCommand, object?>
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
        var prompt = await promptRepository.GetByKeyAsync(draft.Prompt!.PromptKey, cancellationToken)
                     ?? throw new ServiceException($"提示词'{draft.Prompt.PromptKey}'不存在或已删除");
        if (draft.Prompt.Version.HasValue)
        {
            prompt.MarkExpectedVersion(draft.Prompt.Version);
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
        var (json, hash) = AiAgentConfigCodec.Freeze(draft, prompt);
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
