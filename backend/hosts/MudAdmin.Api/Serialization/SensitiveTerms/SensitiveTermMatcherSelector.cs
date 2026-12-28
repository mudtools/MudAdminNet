using MudAdmin.Api.Contracts.Context;

namespace MudAdmin.Api.Serialization.SensitiveTerms;

/// <summary>按规则集、当前用户与生效时间选择输出/守卫/还原匹配器。</summary>
public sealed class SensitiveTermMatcherSelector(TimeProvider timeProvider)
{
    internal SensitiveTermMatcherSelection Select(SensitiveTermRuleSet ruleSet, LoginUser? user)
    {
        if (!ruleSet.HasConditionalRules && user?.IsSuperAdmin == true)
        {
            return new SensitiveTermMatcherSelection(TermAliasMatcher.Empty, TermAliasMatcher.Empty,
                TermAliasMatcher.Empty, Bypass: true);
        }

        if (!ruleSet.HasConditionalRules)
        {
            return new SensitiveTermMatcherSelection(ruleSet.DefaultOutputMatcher, ruleSet.DefaultGuardMatcher,
                ruleSet.DefaultRestoreMatcher, Bypass: false);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var activeOutputRules = new List<SensitiveTermRule>();
        var restorePairs = new List<(string From, string To)>();
        foreach (var rule in ruleSet.AllRules)
        {
            var exempt = rule.IsExemptFor(user);
            if (!exempt)
            {
                restorePairs.Add((rule.Alias, rule.Term));
                if (rule.IsEffectiveAt(now))
                {
                    activeOutputRules.Add(rule);
                }
            }
        }

        return new SensitiveTermMatcherSelection(
            TermAliasMatcher.Create(activeOutputRules.Select(static rule => (rule.Term, rule.Alias))),
            TermAliasMatcher.Create(activeOutputRules.Select(static rule => (rule.Term, rule.Term))),
            TermAliasMatcher.Create(restorePairs),
            Bypass: false);
    }
}

internal sealed record SensitiveTermMatcherSelection(
    TermAliasMatcher Output,
    TermAliasMatcher Guard,
    TermAliasMatcher Restore,
    bool Bypass);
