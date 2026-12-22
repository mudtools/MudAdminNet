using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Hosting.Observability;

/// <summary>
/// 外部文档解析调用的成本归因绑定：把解析器发出的归因事件转发到 <c>sys_ai_usage</c>（scene=<c>index</c>）。
/// 放在执行端组合根而不是适配器内，避免适配器与模块直接依赖用量端口。
/// </summary>
public static class ExternalParserUsageBinder
{
    /// <summary>从容器解析记录器并生成回调；未装配记录器时返回 null（不影响解析主流程）。</summary>
    public static ExternalDocumentParseUsageHandler? FromServices(IServiceProvider provider)
    {
        var recorder = provider.GetService<IAiUsageRecorder>();
        if (recorder is null)
        {
            return null;
        }

        return (usage, ct) => recorder.RecordAsync(usage.UserId,
            $"external:{AiKnowledgeParseProfile.Normalize(usage.Profile)}",
            AiKnowledgeParseProfile.DisplayName(usage.Profile),
            AiUsageScenes.Index, usage.StartedAtTimestamp, 0, 0, usage.Success, ct);
    }
}
