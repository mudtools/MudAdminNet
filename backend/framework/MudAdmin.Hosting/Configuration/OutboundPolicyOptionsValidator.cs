using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration;

/// <summary>
/// 出站策略启动校验（对应 docs/需求说明-01-系统基础设施.md 的空值语义单一化）：
/// <list type="bullet">
/// <item><c>Mode=AllowList</c> 必须登记非空白名单，否则拒绝启动（否则等于"开了限制但谁都放行"或"谁都不放行"）；</item>
/// <item><c>Mode=Disabled</c> / <c>PublicOnly</c> 必须保持空白名单，否则拒绝启动（防止"以为开了白名单其实没生效"）；</item>
/// <item>白名单里的空串/纯空白项视为配置错误。</item>
/// </list>
/// 校验失败即拒绝启动，与项目"宁可起不来也不静默失效"的取向一致。
/// </summary>
public sealed class OutboundPolicyOptionsValidator : IValidateOptions<OutboundPolicyOptions>
{
    public ValidateOptionsResult Validate(string? name, OutboundPolicyOptions options)
    {
        var errors = new List<string>();
        Check(errors, nameof(options.Workflow), options.Workflow);
        Check(errors, nameof(options.FormOptions), options.FormOptions);
        Check(errors, nameof(options.AiRemoteFile), options.AiRemoteFile);
        Check(errors, nameof(options.AiParser), options.AiParser);
        Check(errors, nameof(options.AiWebSearch), options.AiWebSearch);
        Check(errors, nameof(options.AiDecisionHead), options.AiDecisionHead);

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static void Check(List<string> errors, string target, OutboundTargetOptions policy)
    {
        var path = $"{OutboundPolicyOptions.SectionName}:{target}";
        var hosts = policy.AllowedHosts ?? [];
        if (hosts.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add($"{path}:AllowedHosts 含空白项（请删除空串或填写真实主机名）");
        }

        switch (policy.Mode)
        {
            case OutboundMode.AllowList when hosts.Length == 0:
                errors.Add($"{path}:Mode=AllowList 但 AllowedHosts 为空：必须登记允许出站的主机（支持 *.example.com）");
                break;

            case OutboundMode.Disabled or OutboundMode.PublicOnly when hosts.Length > 0:
                errors.Add($"{path}:Mode={policy.Mode} 时 AllowedHosts 必须为空" +
                           $"（当前 {hosts.Length} 项不会生效，确认是否应改为 Mode=AllowList）");
                break;

            case not (OutboundMode.Disabled or OutboundMode.PublicOnly or OutboundMode.AllowList):
                errors.Add($"{path}:Mode={policy.Mode} 非法：只接受 Disabled、PublicOnly、AllowList");
                break;
        }
    }
}
