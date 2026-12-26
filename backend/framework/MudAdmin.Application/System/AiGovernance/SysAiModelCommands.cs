using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>新增 AI 模型（POST /ai/model）</summary>
public sealed record AddSysAiModelCommand(SysAiModelBo Body) : ICommand<object?>;

/// <summary>修改 AI 模型（PUT /ai/model；apiKey 留空 = 保持原值）</summary>
public sealed record UpdateSysAiModelCommand(SysAiModelBo Body) : ICommand<object?>;

/// <summary>启用/停用 AI 模型（PUT /ai/model/changeStatus；默认模型不可停用）</summary>
public sealed record ChangeSysAiModelStatusCommand(SysAiModelBo Body) : ICommand<object?>;

/// <summary>设为默认模型（PUT /ai/model/setDefault；要求已启用）</summary>
public sealed record SetDefaultSysAiModelCommand(long Id) : ICommand<object?>;

/// <summary>批量删除 AI 模型（DELETE /ai/model/{ids}；默认模型不可删）</summary>
public sealed record DeleteSysAiModelCommand(long[] Ids) : ICommand<object?>;

/// <summary>AI 模型分页（GET /ai/model/list）</summary>
public sealed record GetSysAiModelPageQuery(PageQuery Page, SysAiModelQueryBo Query, string? Keyword)
    : IQuery<PageResult<SysAiModelVo>>;

/// <summary>AI 模型详情（GET /ai/model/{id}）</summary>
public sealed record GetSysAiModelQuery(long Id) : IQuery<SysAiModelVo?>;

/// <summary>
/// 模型模板预设目录（GET /ai/model/presets）：模型页「从模板快速填充」的后端唯一真源；
/// <paramref name="ModelType"/> 为空返回全部用途，否则按 Chat/Embedding/Rerank 过滤。
/// </summary>
public sealed record GetAiProviderModelPresetsQuery(string? ModelType = null)
    : IQuery<IReadOnlyList<AiProviderModelPresetVo>>;

/// <summary>
/// 新增 Handler：模型标识唯一；新增即默认时先把其它默认项清零（同一事务，保证"最多一个默认"）。
/// </summary>
public sealed class AddSysAiModelCommandHandler(
    ISysAiModelRepository repository,
    IAiModelRegistry registry) : ICommandHandler<AddSysAiModelCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysAiModelCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = SysAiModel.Create(body.ModelKey, body.ModelType, body.DisplayName, body.Provider, body.BaseUrl,
            body.ApiKey, body.ModelName, body.TimeoutSeconds, body.MaxContextMessages, body.SystemPrompt,
            body.SupportsTools, body.Status, body.IsDefault, body.Remark, body.FallbackChain,
            body.DailyCallLimit, body.DailyTokenLimit,
            body.SupportsVision, body.Temperature, body.TopP, body.MaxOutputTokens, body.Dimension,
            body.ReasoningEffort, body.ReasoningOutput, contextWindowTokens: body.ContextWindowTokens,
            body.SupportsStructuredOutput, body.SupportsReasoning,
            tokenizerAssetId: body.TokenizerAssetId, maxTokens: body.MaxTokens, batchSize: body.BatchSize);

        if (await repository.ExistsByKeyAsync(entity.ModelKey, null, cancellationToken))
        {
            throw new ServiceException($"模型标识'{entity.ModelKey}'已存在");
        }
        if (entity.IsDefaultModel && !entity.IsEnabled)
        {
            throw new ServiceException("只有启用的模型才能设为默认");
        }

        await SysAiModelFallback.EnsureTargetAsync(repository, entity, cancellationToken);

        if (entity.IsDefaultModel)
        {
            await repository.SetAllDefaultAsync(entity.ModelType, false, cancellationToken);
        }

        await repository.AddAsync(entity, cancellationToken);
        registry.Invalidate();
        return entity.Id;
    }
}

/// <summary>修改 Handler：标识可改但需唯一；<c>IsDefault</c> 变更同样走"先清零再置位"。</summary>
public sealed class UpdateSysAiModelCommandHandler(
    ISysAiModelRepository repository,
    IAiModelRegistry registry) : ICommandHandler<UpdateSysAiModelCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysAiModelCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("模型主键不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("模型不存在，无法修改");
        var previousKey = entity.ModelKey;
        var previousType = entity.ModelType;

        if (!string.IsNullOrWhiteSpace(body.ModelKey)
            && !string.Equals(body.ModelKey.Trim(), entity.ModelKey, StringComparison.Ordinal))
        {
            if (await repository.ExistsByKeyAsync(body.ModelKey.Trim(), id, cancellationToken))
            {
                throw new ServiceException($"模型标识'{body.ModelKey.Trim()}'已存在");
            }
            entity.ChangeModelKey(body.ModelKey);
        }

        entity.UpdateDetails(body.DisplayName, body.Provider, body.BaseUrl, body.ApiKey, body.ModelName,
            body.TimeoutSeconds, body.MaxContextMessages, body.SystemPrompt, body.SupportsTools, body.Remark,
            body.FallbackChain, body.DailyCallLimit, body.DailyTokenLimit,
            body.SupportsVision, body.ModelType, body.Temperature, body.TopP,
            body.MaxOutputTokens, body.Dimension, body.ReasoningEffort, body.ReasoningOutput,
            contextWindowTokens: body.ContextWindowTokens,
            body.SupportsStructuredOutput, body.SupportsReasoning,
            tokenizerAssetId: body.TokenizerAssetId, maxTokens: body.MaxTokens, batchSize: body.BatchSize);

        var typeChanged = !string.Equals(previousType, entity.ModelType, StringComparison.Ordinal);
        await SysAiModelFallback.EnsureTargetAsync(repository, entity, cancellationToken);

        var promoteToDefault = false;
        var transferDefault = false;
        if (body.IsDefault is not null)
        {
            var wantDefault = body.IsDefault.Trim() is "Y" or "y";
            if (wantDefault && !entity.IsEnabled)
            {
                throw new ServiceException("只有启用的模型才能设为默认");
            }
            if (!wantDefault && entity.IsDefaultModel)
            {
                throw new ServiceException("默认模型不可取消默认，请先将同类型其他模型设为默认");
            }
            promoteToDefault = wantDefault && !entity.IsDefaultModel;
        }

        // 默认模型切换类型时，把默认身份转移到新类型并清掉该类型的其他默认项。
        transferDefault = typeChanged && entity.IsDefaultModel;
        if (promoteToDefault || transferDefault)
        {
            await repository.SetAllDefaultAsync(entity.ModelType, false, cancellationToken);
            entity.MarkDefault(true);
        }

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        // 改标识或类型后，原有降级引用会悬空或变成跨类型引用：同事务内清掉。
        var keysToClear = new List<string>();
        if (!string.Equals(previousKey, entity.ModelKey, StringComparison.Ordinal))
        {
            keysToClear.Add(previousKey);
        }
        if (typeChanged)
        {
            keysToClear.Add(entity.ModelKey);
        }
        if (keysToClear.Count > 0)
        {
            await repository.ClearFallbackReferencesAsync(keysToClear, cancellationToken);
        }

        registry.Invalidate();
        return null;
    }
}

/// <summary>启停 Handler：停用/启用后立即失效本机与其它节点的模型快照。</summary>
public sealed class ChangeSysAiModelStatusCommandHandler(
    ISysAiModelRepository repository,
    IAiModelRegistry registry) : ICommandHandler<ChangeSysAiModelStatusCommand, object?>
{
    public async ValueTask<object?> Handle(ChangeSysAiModelStatusCommand command, CancellationToken cancellationToken)
    {
        if (command.Body.Id is not { } id)
        {
            throw new ServiceException("模型主键不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("模型不存在");
        if (string.Equals(command.Body.Status, SystemConstants.Disable, StringComparison.Ordinal))
        {
            entity.EnsureCanDisable();
        }

        entity.ChangeStatus(command.Body.Status);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        registry.Invalidate();
        return null;
    }
}

/// <summary>设默认 Handler：先把全部置非默认，再把目标置默认（同一事务，避免中间态无默认可选）。</summary>
public sealed class SetDefaultSysAiModelCommandHandler(
    ISysAiModelRepository repository,
    IAiModelRegistry registry) : ICommandHandler<SetDefaultSysAiModelCommand, object?>
{
    public async ValueTask<object?> Handle(SetDefaultSysAiModelCommand command, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(command.Id, cancellationToken) ?? throw new ServiceException("模型不存在");
        if (!entity.IsEnabled)
        {
            throw new ServiceException("只有启用的模型才能设为默认");
        }

        await repository.SetAllDefaultAsync(entity.ModelType, false, cancellationToken);
        entity.MarkDefault(true);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        registry.Invalidate();
        return null;
    }
}

/// <summary>删除 Handler：默认模型不可删（删完就没有可选默认模型）。</summary>
public sealed class DeleteSysAiModelCommandHandler(
    ISysAiModelRepository repository,
    IAiModelRegistry registry) : ICommandHandler<DeleteSysAiModelCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysAiModelCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        var removedKeys = new List<string>();
        foreach (var id in command.Ids)
        {
            var entity = await repository.GetAsync(id, cancellationToken);
            if (entity is null)
            {
                continue;
            }
            entity.EnsureCanDelete();
            removedKeys.Add(entity.ModelKey);
        }

        await repository.DeleteAsync(command.Ids, cancellationToken);

        // 指向被删模型的降级链同时清掉（否则主模型故障时会去解析一个已删除的 key）
        if (removedKeys.Count > 0)
        {
            await repository.ClearFallbackReferencesAsync(removedKeys, cancellationToken);
        }

        registry.Invalidate();
        return null;
    }
}

/// <summary>
/// 降级链（fallback_chain_json）的跨聚合不变量：
/// 域内只校验格式、层数与自环；每层“存在且启用、同类型”以及链上环（互引）必须查库，因此放在用例层。
/// </summary>
internal static class SysAiModelFallback
{
    public static async Task EnsureTargetAsync(ISysAiModelRepository repository, SysAiModel entity,
        CancellationToken cancellationToken)
    {
        var chain = entity.GetFallbackChain();
        if (chain.Count == 0)
        {
            return;
        }

        // 逐层查库而非只用 Chat 列表：分开暴露"不存在/未启用/类型不一致"三种错误，便于定位与测试。
        foreach (var key in chain)
        {
            var target = await repository.GetByKeyAsync(key, cancellationToken)
                         ?? throw new ServiceException($"降级模型'{key}'不存在");
            if (!target.IsEnabled)
            {
                throw new ServiceException($"降级模型'{key}'未启用，请先启用该模型");
            }
            if (!string.Equals(entity.ModelType, target.ModelType, StringComparison.Ordinal))
            {
                throw new ServiceException($"降级模型'{key}'与当前模型类型不一致，必须使用同类型模型");
            }
        }

        if (await HasCycleAsync(repository, entity, cancellationToken))
        {
            throw new ServiceException("降级链存在循环引用（如 A→B→A），请调整配置避免无限重试");
        }
    }

    /// <summary>
    /// 从当前模型出发沿链游走，遇到已访问节点即互引成环；
    /// 链上节点缺失/停用/跨类型一律视为链终止（不可达），不参与环判定。
    /// </summary>
    private static async Task<bool> HasCycleAsync(ISysAiModelRepository repository, SysAiModel entity,
        CancellationToken cancellationToken)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { entity.ModelKey };
        var current = entity;
        while (true)
        {
            SysAiModel? following = null;
            foreach (var key in current.GetFallbackChain())
            {
                var candidate = await repository.GetByKeyAsync(key, cancellationToken);
                if (candidate is null || !candidate.IsEnabled
                    || !string.Equals(candidate.ModelType, entity.ModelType, StringComparison.Ordinal))
                {
                    continue;
                }

                following = candidate;
                break;
            }

            if (following is null)
            {
                return false;
            }
            if (!visited.Add(following.ModelKey))
            {
                return true;
            }

            current = following;
        }
    }
}
