using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>新增业务敏感词规则（术语/别名唯一 + 交叉冲突校验）</summary>
public sealed record AddSysSensitiveTermRuleCommand(SysSensitiveTermRuleBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改业务敏感词规则（唯一 + 交叉冲突 + 强 CAS）</summary>
public sealed record UpdateSysSensitiveTermRuleCommand(SysSensitiveTermRuleBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>新增规则 Handler：领域归一化 → 唯一/交叉冲突 → 持久化。</summary>
public sealed class AddSysSensitiveTermRuleCommandHandler(ISysSensitiveTermRuleRepository repository)
    : ICommandHandler<AddSysSensitiveTermRuleCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysSensitiveTermRuleCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = SysSensitiveTermRule.Create(body.Term, body.Alias, body.Enabled, body.EffectiveFrom,
            body.EffectiveTo, body.ExemptRoleKeys, body.ExemptPerms, body.Remark);

        await EnsureUniqueAsync(repository, entity.Term, entity.Alias, null, cancellationToken);
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }

    private static async Task EnsureUniqueAsync(ISysSensitiveTermRuleRepository repository, string term, string alias,
        long? excludeId, CancellationToken ct)
    {
        if (await repository.ExistsTermAsync(term, excludeId, ct))
        {
            throw new ServiceException($"敏感词'{term}'已存在");
        }
        if (await repository.ExistsAliasAsync(alias, excludeId, ct))
        {
            throw new ServiceException($"别名'{alias}'已被其它规则使用");
        }
        // 交叉冲突：术语不得等于其它规则的别名，别名不得等于其它规则的术语
        if (await repository.ExistsTermOrAliasAsync(term, excludeId, ct))
        {
            throw new ServiceException($"敏感词'{term}'与现有规则的别名冲突");
        }
        if (await repository.ExistsTermOrAliasAsync(alias, excludeId, ct))
        {
            throw new ServiceException($"别名'{alias}'与现有规则的敏感词冲突");
        }
    }
}

/// <summary>修改规则 Handler：加载 → 期望版本 → 唯一/交叉冲突 → 领域更新 → CAS 保存。</summary>
public sealed class UpdateSysSensitiveTermRuleCommandHandler(ISysSensitiveTermRuleRepository repository)
    : ICommandHandler<UpdateSysSensitiveTermRuleCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysSensitiveTermRuleCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var ruleId = body.RuleId ?? throw new ServiceException("规则主键不能为空");
        var entity = await repository.GetAsync(ruleId, cancellationToken)
                     ?? throw new ServiceException("敏感词规则不存在，无法修改");

        entity.MarkExpectedVersion(body.Version);
        entity.UpdateDetails(body.Term, body.Alias, body.EffectiveFrom, body.EffectiveTo,
            body.ExemptRoleKeys, body.ExemptPerms, body.Remark);
        entity.SetEnabled(body.Enabled);

        if (await repository.ExistsTermAsync(entity.Term, ruleId, cancellationToken))
        {
            throw new ServiceException($"敏感词'{entity.Term}'已存在");
        }
        if (await repository.ExistsAliasAsync(entity.Alias, ruleId, cancellationToken))
        {
            throw new ServiceException($"别名'{entity.Alias}'已被其它规则使用");
        }
        if (await repository.ExistsTermOrAliasAsync(entity.Term, ruleId, cancellationToken))
        {
            throw new ServiceException($"敏感词'{entity.Term}'与现有规则的别名冲突");
        }
        if (await repository.ExistsTermOrAliasAsync(entity.Alias, ruleId, cancellationToken))
        {
            throw new ServiceException($"别名'{entity.Alias}'与现有规则的敏感词冲突");
        }

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}
