using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Api.Serialization.SensitiveTerms;

/// <summary>
/// 单条业务敏感词规则（宿主侧运行态）。
/// 豁免口径与系统级脱敏一致：未登录不豁免；超管豁免；声明角色/权限时须各自命中；均未声明则全员脱敏。
/// </summary>
public sealed class SensitiveTermRule
{
    private readonly string[] _exemptRoleKeys;
    private readonly string[] _exemptPerms;

    public SensitiveTermRule(SensitiveTermRuleSnapshot snapshot)
    {
        RuleId = snapshot.RuleId;
        Term = snapshot.Term;
        Alias = snapshot.Alias;
        Enabled = snapshot.Enabled;
        EffectiveFrom = snapshot.EffectiveFrom;
        EffectiveTo = snapshot.EffectiveTo;
        _exemptRoleKeys = SplitList(snapshot.ExemptRoleKeys);
        _exemptPerms = SplitList(snapshot.ExemptPerms);
    }

    public long RuleId { get; }

    public string Term { get; }

    public string Alias { get; }

    public bool Enabled { get; }

    public DateTime? EffectiveFrom { get; }

    public DateTime? EffectiveTo { get; }

    internal bool RequiresPerRequestEvaluation
        => _exemptRoleKeys.Length > 0 || _exemptPerms.Length > 0 || EffectiveFrom is not null || EffectiveTo is not null;

    /// <summary>是否在指定时刻（UTC）生效</summary>
    public bool IsEffectiveAt(DateTime utcNow)
        => Enabled
           && (EffectiveFrom is null || utcNow >= EffectiveFrom)
           && (EffectiveTo is null || utcNow < EffectiveTo);

    /// <summary>当前用户是否对该规则豁免</summary>
    public bool IsExemptFor(LoginUser? user)
    {
        if (user is null)
        {
            return false;
        }
        if (user.IsSuperAdmin)
        {
            return true;
        }
        if (_exemptRoleKeys.Length == 0 && _exemptPerms.Length == 0)
        {
            return false;
        }

        var roleOk = _exemptRoleKeys.Length == 0 || _exemptRoleKeys.Any(user.RolePermission.Contains);
        var permOk = _exemptPerms.Length == 0 || _exemptPerms.Any(permission =>
            user.MenuPermission.Contains(permission) || user.MenuPermission.Contains(PermissionConstants.AllPermission));
        return roleOk && permOk;
    }

    private static string[] SplitList(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>规则集合（不可变快照）。</summary>
public sealed class SensitiveTermRuleSet
{
    public static readonly SensitiveTermRuleSet Empty = new([]);

    private readonly Lazy<TermAliasMatcher> _defaultOutputMatcher;
    private readonly Lazy<TermAliasMatcher> _defaultGuardMatcher;
    private readonly Lazy<TermAliasMatcher> _defaultRestoreMatcher;

    private SensitiveTermRuleSet(IReadOnlyList<SensitiveTermRule> rules)
    {
        AllRules = rules;
        HasConditionalRules = rules.Any(static rule => rule.RequiresPerRequestEvaluation);
        _defaultOutputMatcher = new Lazy<TermAliasMatcher>(() => TermAliasMatcher.Create(
            rules.Where(static rule => rule.Enabled).Select(static rule => (rule.Term, rule.Alias))));
        _defaultGuardMatcher = new Lazy<TermAliasMatcher>(() => TermAliasMatcher.Create(
            rules.Where(static rule => rule.Enabled).Select(static rule => (rule.Term, rule.Term))));
        _defaultRestoreMatcher = new Lazy<TermAliasMatcher>(() => TermAliasMatcher.Create(
            rules.Select(static rule => (rule.Alias, rule.Term))));
    }

    /// <summary>全部规则（含停用，按主键升序）</summary>
    public IReadOnlyList<SensitiveTermRule> AllRules { get; }

    public bool IsEmpty => AllRules.Count == 0;

    internal bool HasConditionalRules { get; }

    internal TermAliasMatcher DefaultOutputMatcher => _defaultOutputMatcher.Value;

    internal TermAliasMatcher DefaultGuardMatcher => _defaultGuardMatcher.Value;

    internal TermAliasMatcher DefaultRestoreMatcher => _defaultRestoreMatcher.Value;

    public static SensitiveTermRuleSet FromSnapshots(IEnumerable<SensitiveTermRuleSnapshot> snapshots)
        => new(snapshots.Select(static snapshot => new SensitiveTermRule(snapshot)).ToArray());

    public static SensitiveTermRuleSet FromRules(IEnumerable<SensitiveTermRule> rules)
        => new(rules.ToArray());
}

/// <summary>规则快照提供者（宿主单例；数据库不可用时返回空集合或旧快照）。</summary>
public interface ISensitiveTermRuleSetProvider
{
    /// <summary>获取当前快照（TTL 内命中缓存，过期单飞刷新）</summary>
    ValueTask<SensitiveTermRuleSet> GetAsync(CancellationToken ct = default);
}
