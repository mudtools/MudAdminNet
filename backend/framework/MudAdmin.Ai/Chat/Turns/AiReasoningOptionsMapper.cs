using Microsoft.Extensions.AI;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Chat.Turns;

/// <summary>
/// 推理档位映射（纯函数）：模型推理配置 → <see cref="ReasoningOptions"/>。
/// 部署关闭、模型未配置或显式 none 返回 null；Full 在部署未放行时降级为 Summary，避免暴露完整思考链。
/// </summary>
internal static class AiReasoningOptionsMapper
{
    public static ReasoningOptions? Build(AiReasoningOptions settings, AiModelDescriptor model)
    {
        if (!settings.Enabled
            || (model.ReasoningEffort is null && model.ReasoningOutput is null)
            || string.Equals(model.ReasoningEffort, "none", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var effort = model.ReasoningEffort switch
        {
            "low" => ReasoningEffort.Low,
            "medium" => ReasoningEffort.Medium,
            "high" => ReasoningEffort.High,
            "extra_high" => ReasoningEffort.ExtraHigh,
            _ => (ReasoningEffort?)null
        };
        var output = model.ReasoningOutput switch
        {
            "none" => ReasoningOutput.None,
            "summary" => ReasoningOutput.Summary,
            "full" => settings.AllowFullOutput ? ReasoningOutput.Full : ReasoningOutput.Summary,
            _ => (ReasoningOutput?)null
        };
        if (output is null && model.ReasoningEffort is not null)
        {
            output = ReasoningOutput.Summary;
        }
        if (effort is null && model.ReasoningOutput is null)
        {
            return null;
        }

        return new ReasoningOptions { Effort = effort, Output = output };
    }
}
