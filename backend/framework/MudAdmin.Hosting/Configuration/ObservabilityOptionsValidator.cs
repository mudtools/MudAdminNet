using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Hosting.Configuration;

/// <summary>
/// 可观测配置启动校验：OTLP 端点非空时必须为绝对 http/https URI，非法即拒绝启动并指明配置来源键。
/// 关闭开关时跳过端点校验（只采集不导出是合法部署形态）。
/// </summary>
public sealed class ObservabilityOptionsValidator : IValidateOptions<ObservabilityOptions>
{
    public ValidateOptionsResult Validate(string? name, ObservabilityOptions options)
    {
        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        return ObservabilityOptions.TryParseOtlpEndpoint(options.ResolveOtlpEndpoint(), out _, out var error)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail([error!]);
    }
}
