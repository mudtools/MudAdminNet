namespace MudAdmin.Domain.System;

/// <summary>
/// 业务敏感词规则（sys_sensitive_term_rule）。
/// 不变量：术语/别名非空且限长；别名必须是含 ASCII 标点/符号的短标记（如 #TXGC#），不得含空白；
/// 生效窗口起点必须早于终点。规则只停用不删除，保证历史表单中的别名仍可还原。
/// </summary>
public class SysSensitiveTermRule : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>术语长度上限</summary>
    public const int MaxTermLength = 100;

    /// <summary>别名长度上限</summary>
    public const int MaxAliasLength = 100;

    /// <summary>豁免角色/权限列表长度上限</summary>
    public const int MaxExemptListLength = 500;

    /// <summary>规则ID</summary>
    public long RuleId { get; set; }

    /// <summary>真实敏感词</summary>
    public string Term { get; set; } = string.Empty;

    /// <summary>展示别名</summary>
    public string Alias { get; set; } = string.Empty;

    /// <summary>是否启用</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>生效起点（UTC，含）</summary>
    public DateTime? EffectiveFrom { get; set; }

    /// <summary>生效终点（UTC，不含）</summary>
    public DateTime? EffectiveTo { get; set; }

    /// <summary>豁免角色标识（逗号分隔）</summary>
    public string? ExemptRoleKeys { get; set; }

    /// <summary>豁免权限标识（逗号分隔）</summary>
    public string? ExemptPerms { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>新增规则（不变量在领域内校验）</summary>
    public static SysSensitiveTermRule Create(string? term, string? alias, bool enabled, DateTime? effectiveFrom,
        DateTime? effectiveTo, string? exemptRoleKeys, string? exemptPerms, string? remark)
    {
        var normalizedTerm = NormalizeTerm(term);
        var normalizedAlias = NormalizeAlias(alias);
        ValidateWindow(effectiveFrom, effectiveTo);

        return new SysSensitiveTermRule
        {
            Term = normalizedTerm,
            Alias = normalizedAlias,
            Enabled = enabled,
            EffectiveFrom = effectiveFrom,
            EffectiveTo = effectiveTo,
            ExemptRoleKeys = NormalizeList(exemptRoleKeys),
            ExemptPerms = NormalizeList(exemptPerms),
            Remark = remark
        };
    }

    /// <summary>修改规则（不含启停，启停走 SetEnabled）</summary>
    public void UpdateDetails(string? term, string? alias, DateTime? effectiveFrom, DateTime? effectiveTo,
        string? exemptRoleKeys, string? exemptPerms, string? remark)
    {
        var normalizedTerm = NormalizeTerm(term);
        var normalizedAlias = NormalizeAlias(alias);
        ValidateWindow(effectiveFrom, effectiveTo);

        Term = normalizedTerm;
        Alias = normalizedAlias;
        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
        ExemptRoleKeys = NormalizeList(exemptRoleKeys);
        ExemptPerms = NormalizeList(exemptPerms);
        Remark = remark;
    }

    /// <summary>启用/停用（幂等）</summary>
    public void SetEnabled(bool enabled) => Enabled = enabled;

    /// <summary>是否在指定时刻生效（UTC）</summary>
    public bool IsEffectiveAt(DateTime utcNow)
        => Enabled
           && (EffectiveFrom is null || utcNow >= EffectiveFrom)
           && (EffectiveTo is null || utcNow < EffectiveTo);

    /// <summary>别名是否含非字母数字标记字符（如 #，用于区别于普通文本）</summary>
    public static bool HasAliasMarker(string alias)
        => alias.Any(static c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c));

    private static string NormalizeTerm(string? term)
    {
        var value = term?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            throw new DomainException("敏感词不能为空");
        }
        if (value.Length > MaxTermLength)
        {
            throw new DomainException($"敏感词长度不能超过 {MaxTermLength} 个字符");
        }
        return value;
    }

    private static string NormalizeAlias(string? alias)
    {
        var value = alias?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            throw new DomainException("别名不能为空");
        }
        if (value.Length > MaxAliasLength)
        {
            throw new DomainException($"别名长度不能超过 {MaxAliasLength} 个字符");
        }
        if (value.Any(char.IsWhiteSpace))
        {
            throw new DomainException("别名不能包含空白字符");
        }
        if (!HasAliasMarker(value))
        {
            throw new DomainException("别名必须包含至少一个符号（如 #）以区别于普通文本");
        }
        return value;
    }

    private static string? NormalizeList(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var items = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static item => item.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (items.Length == 0)
        {
            return null;
        }
        if (items.Any(static item => item.Length > 100))
        {
            throw new DomainException("豁免角色/权限单项长度不能超过 100 个字符");
        }

        var normalized = string.Join(',', items);
        if (normalized.Length > MaxExemptListLength)
        {
            throw new DomainException($"豁免角色/权限列表长度不能超过 {MaxExemptListLength} 个字符");
        }
        return normalized;
    }

    private static void ValidateWindow(DateTime? from, DateTime? to)
    {
        if (from.HasValue && to.HasValue && from.Value >= to.Value)
        {
            throw new DomainException("生效终点必须晚于生效起点");
        }
    }
}
