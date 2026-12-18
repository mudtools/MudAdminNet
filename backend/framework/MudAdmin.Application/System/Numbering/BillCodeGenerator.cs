using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Numbering;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.System;

/// <summary>
/// 单据编号取号实现：模板在服务端渲染，计数器走 (current_value, current_period) 乐观 CAS，
/// 冲突重读重试；无流水段的模板不写计数器。事务由调用方写命令的 <c>ITransactionalCommand</c> 保证：
/// 业务事务回滚时计数器推进一并回滚，不产生号段空洞。
/// </summary>
public sealed class BillCodeGenerator(
    ISysBillRuleRepository rules,
    ISysBillRuleSequenceRepository sequences,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions) : IBillCodeGenerator
{
    private const int MaxAttempts = 5;

    public async Task<BillCodeResult> NextAsync(BillCodeRequest request, CancellationToken ct = default)
    {
        var rule = await LoadRuleAsync(request.RuleCode, ct);
        var template = rule.Template;
        var now = timeProvider.GetUtcNow();
        var zone = rule.ResolveTimeZone(displayOptions.Value);
        var period = template.ResolvePeriod(now, zone);

        if (!template.HasSerial)
        {
            var staticCode = template.Render(0, request.Variables, now, zone);
            return new BillCodeResult(staticCode, rule.RuleCode, period, 0, now);
        }

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var state = await sequences.GetAsync(rule.Id, ct)
                ?? throw new ServiceException($"单据规则[{rule.RuleName}]计数器缺失，请联系管理员");
            var next = ComputeNext(rule, template, state, period);
            var affected = await sequences.TryAdvanceAsync(rule.Id,
                state.CurrentValue, state.CurrentPeriod, next, period, ct);
            if (affected == 1)
            {
                var code = template.Render(next, request.Variables, now, zone);
                return new BillCodeResult(code, rule.RuleCode, period, next, now);
            }
        }

        throw new ConcurrencyConflictException("取号并发冲突，请重试");
    }

    public async Task<BillCodePreview> PreviewAsync(string ruleCode,
        IReadOnlyDictionary<string, string?>? variables = null, CancellationToken ct = default)
    {
        var rule = await LoadRuleAsync(ruleCode, ct);
        var template = rule.Template;
        var now = timeProvider.GetUtcNow();
        var zone = rule.ResolveTimeZone(displayOptions.Value);
        var period = template.ResolvePeriod(now, zone);
        var missing = new List<string>();

        if (!template.HasSerial)
        {
            var code = template.Render(0, variables, now, zone, allowMissingVariables: true,
                missingVariables: missing);
            return new BillCodePreview(code, rule.RuleCode, period, null, missing);
        }

        var state = await sequences.GetAsync(rule.Id, ct);
        var samePeriod = state is not null && string.Equals(state.CurrentPeriod, period, StringComparison.Ordinal);
        var serial = samePeriod ? state!.CurrentValue + template.Step : template.Start;
        if (serial > template.MaxSerial)
        {
            throw new ServiceException(OverflowMessage(rule, template));
        }

        var previewCode = template.Render(serial, variables, now, zone, allowMissingVariables: true,
            missingVariables: missing);
        return new BillCodePreview(previewCode, rule.RuleCode, period, serial, missing);
    }

    public async Task EnsureUsableAsync(string ruleCode, CancellationToken ct = default)
    {
        var rule = await LoadRuleAsync(ruleCode, ct);
        _ = rule.Template;
    }

    private static long ComputeNext(SysBillRule rule, BillCodeTemplate template,
        SysBillRuleSequence state, string period)
    {
        long next;
        try
        {
            next = string.Equals(state.CurrentPeriod, period, StringComparison.Ordinal)
                ? checked(state.CurrentValue + template.Step)
                : template.Start;
        }
        catch (OverflowException)
        {
            throw new ServiceException(OverflowMessage(rule, template));
        }

        if (next > template.MaxSerial)
        {
            throw new ServiceException(OverflowMessage(rule, template));
        }
        return next;
    }

    private static string OverflowMessage(SysBillRule rule, BillCodeTemplate template)
        => $"编码规则[{rule.RuleName}]流水号已达 {template.SerialWidth} 位上限，请扩展位数或重置流水";

    private async Task<SysBillRule> LoadRuleAsync(string ruleCode, CancellationToken ct)
    {
        var normalized = SysBillRule.NormalizeCode(ruleCode);
        var rule = await rules.GetByCodeAsync(normalized, ct)
                   ?? throw new ServiceException($"单据规则[{normalized}]不存在");
        if (rule.IsDisabled)
        {
            throw new ServiceException($"单据规则[{rule.RuleName}]已停用");
        }
        return rule;
    }
}
