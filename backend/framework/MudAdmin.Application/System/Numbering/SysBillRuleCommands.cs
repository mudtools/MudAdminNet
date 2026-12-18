using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.Application.System;

/// <summary>新增单据规则（计数器与规则同事务创建）</summary>
public sealed record AddSysBillRuleCommand(SysBillRuleBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改单据规则（编码不可改；已发号后流水语义与唯一标志冻结）</summary>
public sealed record UpdateSysBillRuleCommand(SysBillRuleBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>启停规则（行内操作，弱 CAS）</summary>
public sealed record ChangeSysBillRuleStatusCommand(long Id, string? Status, int? Version)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>删除规则（已发号或已被已发布表单引用时拒绝）</summary>
public sealed record DeleteSysBillRuleCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>重置流水（原因必填，落操作日志；唯一规则禁止重置）</summary>
public sealed record ResetSysBillRuleSequenceCommand(SysBillRuleResetBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>编号试算（只读，不占号）</summary>
public sealed record PreviewBillCodeCommand(BillCodePreviewBo Body) : ICommand<BillCodePreviewVo>;

/// <summary>新增规则 Handler：编码归一 → 墓碑清理 → 编码唯一 → 领域工厂 → 计数器同事务创建。</summary>
public sealed class AddSysBillRuleCommandHandler(
    ISysBillRuleRepository repository,
    ISysBillRuleSequenceRepository sequences)
    : ICommandHandler<AddSysBillRuleCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysBillRuleCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var code = SysBillRule.NormalizeCode(body.RuleCode);
        await repository.PurgeDeletedAsync(code, cancellationToken);
        if (await repository.ExistsByCodeAsync(code, null, cancellationToken))
        {
            throw new ServiceException($"新增单据规则失败，规则编码'{code}'已存在");
        }

        var entity = SysBillRule.Create(code, body.RuleName, body.Category, body.Segments,
            body.UniqueFlag, body.TimeZone, body.Status, body.Sort ?? 0, body.Remark);
        await repository.AddAsync(entity, cancellationToken);

        if (entity.Template.HasSerial)
        {
            await sequences.AddAsync(SysBillRuleSequence.CreateInitial(entity), cancellationToken);
        }
        return null;
    }
}

/// <summary>
/// 修改规则 Handler：编码不可改 → 加载聚合（强 CAS）→ 判定是否已发号 →
/// 领域更新（已发号冻结流水语义）→ CAS 落库 → 计数器随模板变更同步。
/// </summary>
public sealed class UpdateSysBillRuleCommandHandler(
    ISysBillRuleRepository repository,
    ISysBillRuleSequenceRepository sequences)
    : ICommandHandler<UpdateSysBillRuleCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysBillRuleCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("规则主键不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken)
                     ?? throw new ServiceException("单据规则不存在，无法修改");
        if (body.RuleCode is not null
            && !string.Equals(SysBillRule.NormalizeCode(body.RuleCode), entity.RuleCode, StringComparison.Ordinal))
        {
            throw new ServiceException("规则编码创建后不允许修改");
        }

        entity.MarkExpectedVersion(body.Version);
        EnsureSystemRuleUnchanged(entity, body);
        var currentTemplate = entity.Template;
        var sequence = currentTemplate.HasSerial ? await sequences.GetAsync(id, cancellationToken) : null;
        var hasIssued = HasIssued(currentTemplate, sequence);

        entity.UpdateDetails(body.RuleName, body.Category, body.Segments, body.UniqueFlag,
            body.TimeZone, body.Status, body.Sort ?? entity.Sort, body.Remark, hasIssued);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        await SyncSequenceAsync(entity, currentTemplate, sequence, hasIssued, cancellationToken);
        return null;
    }

    /// <summary>
    /// 系统内置规则只允许改名称/分类/时区/排序/备注：模板与唯一标志决定业务表编码格式，
    /// 放开修改会让已发编码与新编码混在同一列，且无法回滚。
    /// </summary>
    private static void EnsureSystemRuleUnchanged(SysBillRule entity, SysBillRuleBo body)
    {
        if (!SystemBillRuleCodes.IsSystem(entity.RuleCode))
        {
            return;
        }

        if (body.Segments is not null
            && !string.Equals(BillCodeTemplate.Build(body.Segments).ToJson(), entity.SegmentsJson,
                StringComparison.Ordinal))
        {
            throw new ServiceException($"系统内置编号规则'{entity.RuleName}'的模板不允许修改");
        }

        if (!string.IsNullOrWhiteSpace(body.UniqueFlag)
            && !string.Equals(body.UniqueFlag.Trim().ToUpperInvariant(), entity.UniqueFlag, StringComparison.Ordinal))
        {
            throw new ServiceException($"系统内置编号规则'{entity.RuleName}'的唯一标志不允许修改");
        }
    }

    private async Task SyncSequenceAsync(SysBillRule rule, BillCodeTemplate currentTemplate,
        SysBillRuleSequence? sequence, bool hasIssued, CancellationToken ct)
    {
        var next = rule.Template;
        if (!next.HasSerial)
        {
            // 未发号时允许移除流水段：计数器随之物理删除
            if (sequence is not null)
            {
                await sequences.DeleteByRuleIdsAsync([rule.Id], ct);
            }
            return;
        }

        if (sequence is null)
        {
            await sequences.AddAsync(SysBillRuleSequence.CreateInitial(rule), ct);
            return;
        }

        var serialChanged = next.Start != currentTemplate.Start || next.Step != currentTemplate.Step
                            || !string.Equals(next.SerialReset, currentTemplate.SerialReset, StringComparison.Ordinal);
        if (hasIssued || !serialChanged)
        {
            return;
        }

        // 未发号但起点/步长/周期被改：计数器 CAS 归位；期间若有人取号则整体回滚，避免吞掉已发号
        var affected = await sequences.TryAdvanceAsync(rule.Id, sequence.CurrentValue, sequence.CurrentPeriod,
            next.Start - next.Step, string.Empty, ct);
        if (affected != 1)
        {
            throw new ConcurrencyConflictException("规则模板已被修改，请刷新后重试");
        }
    }

    private static bool HasIssued(BillCodeTemplate template, SysBillRuleSequence? sequence)
        => sequence is not null
           && (sequence.CurrentValue > template.Start - template.Step || sequence.CurrentPeriod.Length > 0);
}

/// <summary>启停规则 Handler（幂等；源端行内操作不带强 CAS，此处同样只防并发丢更新）。</summary>
public sealed class ChangeSysBillRuleStatusCommandHandler(ISysBillRuleRepository repository)
    : ICommandHandler<ChangeSysBillRuleStatusCommand, object?>
{
    public async ValueTask<object?> Handle(ChangeSysBillRuleStatusCommand command, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("单据规则不存在");
        if (SystemBillRuleCodes.IsSystem(entity.RuleCode)
            && string.Equals(command.Status?.Trim(), SystemConstants.Disable, StringComparison.Ordinal))
        {
            throw new ServiceException($"系统内置编号规则'{entity.RuleName}'不允许停用");
        }
        entity.MarkExpectedVersion(command.Version);
        entity.ChangeStatus(command.Status);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>
/// 删除规则 Handler：全部可见性校验（不存在即整体拒绝）→ 已发号拒绝 → 已被已发布表单引用拒绝 →
/// 计数器与规则同事务物理/逻辑删除。
/// </summary>
public sealed class DeleteSysBillRuleCommandHandler(
    ISysBillRuleRepository repository,
    ISysBillRuleSequenceRepository sequences)
    : ICommandHandler<DeleteSysBillRuleCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysBillRuleCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        var list = await repository.GetByIdsAsync(command.Ids, cancellationToken);
        if (list.Count != command.Ids.Distinct().Count())
        {
            throw new ServiceException("单据规则不存在");
        }

        foreach (var rule in list)
        {
            if (SystemBillRuleCodes.IsSystem(rule.RuleCode))
            {
                throw new ServiceException($"系统内置编号规则'{rule.RuleName}'不允许删除");
            }
            var template = rule.Template;
            if (template.HasSerial)
            {
                var sequence = await sequences.GetAsync(rule.Id, cancellationToken);
                if (sequence is not null
                    && (sequence.CurrentValue > template.Start - template.Step || sequence.CurrentPeriod.Length > 0))
                {
                    throw new ServiceException($"单据规则'{rule.RuleName}'已产生流水号，不能删除，请改为停用");
                }
            }
            if (await repository.IsReferencedByPublishedFormAsync(rule.RuleCode, cancellationToken))
            {
                throw new ServiceException($"单据规则'{rule.RuleName}'已被在线表单引用，不能删除");
            }
        }

        await sequences.DeleteByRuleIdsAsync(command.Ids, cancellationToken);
        await repository.DeleteAsync(command.Ids, cancellationToken);
        return null;
    }
}

/// <summary>重置流水 Handler：唯一规则禁止（构造性唯一依赖单调不重置）；重置到 start - step。</summary>
public sealed class ResetSysBillRuleSequenceCommandHandler(
    ISysBillRuleRepository repository,
    ISysBillRuleSequenceRepository sequences)
    : ICommandHandler<ResetSysBillRuleSequenceCommand, object?>
{
    public async ValueTask<object?> Handle(ResetSysBillRuleSequenceCommand command, CancellationToken cancellationToken)
    {
        if (command.Body.Id is not { } id)
        {
            throw new ServiceException("规则主键不能为空");
        }

        var rule = await repository.GetAsync(id, cancellationToken)
                   ?? throw new ServiceException("单据规则不存在");
        var template = rule.Template;
        if (!template.HasSerial)
        {
            throw new ServiceException("该规则不含流水段，无需重置");
        }
        if (rule.IsUnique)
        {
            throw new ServiceException("要求唯一的规则禁止重置流水，重置可能导致已发编号重复");
        }

        var sequence = await sequences.GetAsync(id, cancellationToken);
        if (sequence is null)
        {
            await sequences.AddAsync(SysBillRuleSequence.CreateInitial(rule), cancellationToken);
            return null;
        }

        await sequences.ResetAsync(id, template.Start - template.Step, string.Empty, cancellationToken);
        return null;
    }
}

/// <summary>编号试算 Handler（只读命令，不进事务，不写库）。</summary>
public sealed class PreviewBillCodeCommandHandler(IBillCodeGenerator generator)
    : ICommandHandler<PreviewBillCodeCommand, BillCodePreviewVo>
{
    public async ValueTask<BillCodePreviewVo> Handle(PreviewBillCodeCommand command,
        CancellationToken cancellationToken)
    {
        var result = await generator.PreviewAsync(command.Body.RuleCode!, command.Body.Variables, cancellationToken);
        return new BillCodePreviewVo
        {
            Code = result.Code,
            RuleCode = result.RuleCode,
            Period = result.Period,
            Serial = result.Serial,
            MissingVariables = result.MissingVariables.ToList()
        };
    }
}
