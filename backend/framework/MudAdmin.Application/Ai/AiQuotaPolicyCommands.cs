using System.Globalization;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>新增额度策略（POST /ai/quota/policy）</summary>
public sealed record CreateAiQuotaPolicyCommand(AiQuotaPolicyBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改额度策略（PUT /ai/quota/policy；改值对全部绑定生效）</summary>
public sealed record UpdateAiQuotaPolicyCommand(AiQuotaPolicyBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量删除额度策略（DELETE /ai/quota/policy/{ids}；被引用时拒绝）</summary>
public sealed record DeleteAiQuotaPolicyCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>新增策略 Handler：名称唯一 + 数值不变量，落库后失效额度快照。</summary>
public sealed class CreateAiQuotaPolicyCommandHandler(
    ISysAiQuotaPolicyRepository repository,
    IAiQuotaResolver resolver) : ICommandHandler<CreateAiQuotaPolicyCommand, object?>
{
    public async ValueTask<object?> Handle(CreateAiQuotaPolicyCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = AiQuotaGuard.CreatePolicy(body);
        if (await repository.ExistsByNameAsync(entity.Name, null, cancellationToken))
        {
            throw new ServiceException("策略名称已存在，请更换");
        }

        await repository.AddAsync(entity, cancellationToken);
        resolver.Invalidate();
        return entity.Id;
    }
}

/// <summary>修改策略 Handler：名称变更时按新名称重跑唯一性校验。</summary>
public sealed class UpdateAiQuotaPolicyCommandHandler(
    ISysAiQuotaPolicyRepository repository,
    IAiQuotaResolver resolver) : ICommandHandler<UpdateAiQuotaPolicyCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateAiQuotaPolicyCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("额度策略主键不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken)
            ?? throw new ServiceException("额度策略不存在，无法修改");

        var draft = AiQuotaGuard.CreatePolicy(body);
        if (await repository.ExistsByNameAsync(draft.Name, id, cancellationToken))
        {
            throw new ServiceException("策略名称已存在，请更换");
        }

        entity.Update(draft.Name, draft.DailyCallLimit, draft.DailyTokenLimit, draft.Remark);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("操作失败");
        }

        resolver.Invalidate();
        return null;
    }
}

/// <summary>删除策略 Handler：被绑定引用时直接拒绝（策略是共享模板，删掉会让绑定失去数值）。</summary>
public sealed class DeleteAiQuotaPolicyCommandHandler(
    ISysAiQuotaPolicyRepository repository,
    ISysAiQuotaAssignmentRepository assignmentRepository,
    IAiQuotaResolver resolver) : ICommandHandler<DeleteAiQuotaPolicyCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteAiQuotaPolicyCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        var counts = await assignmentRepository.CountByPolicyIdsAsync(command.Ids, cancellationToken);
        foreach (var id in command.Ids)
        {
            var bound = counts.GetValueOrDefault(id);
            if (bound <= 0)
            {
                continue;
            }

            var policy = await repository.GetAsync(id, cancellationToken);
            var name = policy?.Name ?? id.ToString(CultureInfo.InvariantCulture);
            throw new ServiceException($"策略『{name}』已被 {bound} 个绑定引用，请先解绑");
        }

        await repository.DeleteAsync(command.Ids, cancellationToken);
        resolver.Invalidate();
        return null;
    }
}
