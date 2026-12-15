using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>新增额度配置（POST /ai/quota）</summary>
public sealed record CreateAiQuotaCommand(AiQuotaBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改额度配置（PUT /ai/quota；目标或模型变更时按新组合校验唯一性）</summary>
public sealed record UpdateAiQuotaCommand(AiQuotaBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量删除额度配置（DELETE /ai/quota/{ids}）</summary>
public sealed record DeleteAiQuotaCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 新增 Handler：目标存在（用户/部门）、模型标识存在且为对话模型、双上限至少一个 &gt; 0、
/// 同「目标类型 + 目标 ID + 模型标识」唯一，全部通过后才落库并失效额度快照。
/// </summary>
public sealed class CreateAiQuotaCommandHandler(
    ISysAiQuotaRepository repository,
    ISysAiModelRepository modelRepository,
    IAiQuotaResolver resolver,
    ISystemDirectory directory) : ICommandHandler<CreateAiQuotaCommand, object?>
{
    public async ValueTask<object?> Handle(CreateAiQuotaCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = AiQuotaGuard.CreateEntity(body);
        await AiQuotaGuard.EnsureTargetExistsAsync(directory, entity.TargetType, entity.TargetId, cancellationToken);
        await AiQuotaGuard.EnsureModelKeyUsableAsync(modelRepository, entity.ModelKey, cancellationToken);

        if (await repository.ExistsAsync(entity.TargetType, entity.TargetId, entity.ModelKey, null, cancellationToken))
        {
            throw new ServiceException($"该{AiQuotaGuard.DescribeTarget(entity.TargetType)}在「{AiQuotaGuard.DescribeModel(entity.ModelKey)}」下已配置额度");
        }

        await repository.AddAsync(entity, cancellationToken);
        resolver.Invalidate();
        return entity.Id;
    }
}

/// <summary>修改 Handler：主键必填；目标/模型变化后按新组合重跑存在性与唯一性校验。</summary>
public sealed class UpdateAiQuotaCommandHandler(
    ISysAiQuotaRepository repository,
    ISysAiModelRepository modelRepository,
    IAiQuotaResolver resolver,
    ISystemDirectory directory) : ICommandHandler<UpdateAiQuotaCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateAiQuotaCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("额度配置主键不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken)
            ?? throw new ServiceException("额度配置不存在，无法修改");

        // 先算出归一后的目标与模型再校验，保证唯一性检查针对的是将要落库的组合
        var draft = AiQuotaGuard.CreateEntity(body);
        await AiQuotaGuard.EnsureTargetExistsAsync(directory, draft.TargetType, draft.TargetId, cancellationToken);
        await AiQuotaGuard.EnsureModelKeyUsableAsync(modelRepository, draft.ModelKey, cancellationToken);

        if (await repository.ExistsAsync(draft.TargetType, draft.TargetId, draft.ModelKey, id, cancellationToken))
        {
            throw new ServiceException($"该{AiQuotaGuard.DescribeTarget(draft.TargetType)}在「{AiQuotaGuard.DescribeModel(draft.ModelKey)}」下已配置额度");
        }

        entity.Update(draft.TargetType, draft.TargetId, draft.ModelKey, draft.DailyCallLimit, draft.DailyTokenLimit,
            draft.Remark);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        resolver.Invalidate();
        return null;
    }
}

/// <summary>删除 Handler：主键不存在跳过，删完统一失效一次额度快照。</summary>
public sealed class DeleteAiQuotaCommandHandler(
    ISysAiQuotaRepository repository,
    IAiQuotaResolver resolver) : ICommandHandler<DeleteAiQuotaCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteAiQuotaCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        await repository.DeleteAsync(command.Ids, cancellationToken);
        resolver.Invalidate();
        return null;
    }
}

/// <summary>
/// 额度配置的写前校验（用例层跨聚合不变量：目标存在性、模型合法性、双上限语义）。
/// 实体只保证自身形态，目标/模型必须查库，因此集中在此避免新增与修改各写一份口径。
/// </summary>
internal static class AiQuotaGuard
{
    /// <summary>由 BO 构造实体，并把领域异常翻译为应用层业务异常（前端可展示）</summary>
    public static SysAiQuota CreateEntity(AiQuotaBo body)
    {
        try
        {
            return SysAiQuota.Create(body.TargetType, body.TargetId ?? 0, body.ModelKey, body.DailyCallLimit,
                body.DailyTokenLimit, body.Remark);
        }
        catch (DomainException ex)
        {
            throw new ServiceException(ex.Message);
        }
    }

    /// <summary>目标必须是存在且启用的用户/部门（停用目标配了也不生效，直接拒绝避免脏配置）</summary>
    public static async Task EnsureTargetExistsAsync(ISystemDirectory directory, string targetType, long targetId,
        CancellationToken cancellationToken)
    {
        if (targetId <= 0)
        {
            throw new ServiceException("额度目标 ID 必须大于 0");
        }

        IReadOnlyList<long> enabled;
        if (string.Equals(targetType, SysAiQuota.UserTargetType, StringComparison.Ordinal))
        {
            enabled = await directory.GetEnabledUserIdsAsync([targetId], cancellationToken);
        }
        else if (string.Equals(targetType, SysAiQuota.DeptTargetType, StringComparison.Ordinal))
        {
            enabled = await directory.GetEnabledDeptIdsAsync([targetId], cancellationToken);
        }
        else
        {
            throw new ServiceException("额度目标类型仅支持 User 或 Dept");
        }

        if (enabled.Count == 0)
        {
            throw new ServiceException($"{(string.Equals(targetType, SysAiQuota.UserTargetType, StringComparison.Ordinal) ? "用户" : "部门")}{targetId}不存在或已停用");
        }
    }

    /// <summary>通配模型直接放行；具体模型必须存在且用途为对话（额度只约束对话链路）</summary>
    public static async Task EnsureModelKeyUsableAsync(ISysAiModelRepository modelRepository, string modelKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(modelKey))
        {
            return;
        }

        var model = await modelRepository.GetByKeyAsync(modelKey, cancellationToken)
            ?? throw new ServiceException($"模型'{modelKey}'不存在");
        if (!string.Equals(model.ModelType, AiModelTypes.Chat, StringComparison.Ordinal))
        {
            throw new ServiceException($"模型'{modelKey}'不是对话模型，额度只能配置给对话模型");
        }
    }

    public static string DescribeTarget(string targetType) =>
        string.Equals(targetType, SysAiQuota.UserTargetType, StringComparison.Ordinal) ? "用户" : "部门";

    public static string DescribeModel(string modelKey) =>
        string.IsNullOrEmpty(modelKey) ? "全部模型" : modelKey;
}
