namespace MudAdmin.Domain.System;

/// <summary>
/// 单据编号计数器（sys_bill_rule_sequence，物理删除）。
/// 语义：current_value 为“最后已发出的流水值”，新规则初始化为 start - step；
/// current_period 为最后发号周期键（none 时为空串），周期变化时从 start 重新开始。
/// </summary>
public class SysBillRuleSequence : AuditableEntity
{
    /// <summary>计数器主键</summary>
    public long Id { get; set; }

    /// <summary>规则主键（唯一索引）</summary>
    public long RuleId { get; set; }

    /// <summary>最后已发出的流水值</summary>
    public long CurrentValue { get; set; }

    /// <summary>最后发号周期键（yyyyMMdd/yyyyMM/yyyy/空）</summary>
    public string CurrentPeriod { get; set; } = string.Empty;

    /// <summary>按规则模板构造初始计数器（current_value = start - step，首号即 start）</summary>
    public static SysBillRuleSequence CreateInitial(SysBillRule rule)
    {
        var template = rule.Template;
        return new SysBillRuleSequence
        {
            RuleId = rule.Id,
            CurrentValue = template.Start - template.Step,
            CurrentPeriod = string.Empty
        };
    }
}
