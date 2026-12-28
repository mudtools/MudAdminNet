using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Compile;

/// <summary>
/// 重试策略规则：retryPolicy 适用节点类型、retryOn 条数（1~2）与错误码白名单。
/// </summary>
internal sealed class RetryPolicyRule : IAiCompileRule
{
    /// <summary>节点重试策略不允许声明时的编译 issue code。</summary>
    private const string NodeRetryNotAllowed = "NODE_RETRY_NOT_ALLOWED";

    /// <inheritdoc />
    public void Validate(CompileContext context)
    {
        foreach (var node in context.Nodes.Values)
        {
            if (node.Params is not { ValueKind: JsonValueKind.Object } parameters
                || !parameters.TryGetProperty("retryPolicy", out var policy)
                || policy.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                continue;
            }

            var allowWriteTools = node.Type == AiNodeTypes.Agent
                && parameters.TryGetProperty("allowWriteTools", out var flag)
                && flag.ValueKind == JsonValueKind.True;
            if (!RetryPolicy.IsNodeTypeAllowed(node.Type) || allowWriteTools)
            {
                context.Issues.Add(context.Issue(node.NodeId, "params.retryPolicy", NodeRetryNotAllowed,
                    $"节点类型 {node.Type} 不允许配置 retryPolicy（仅 LLM、只读 Agent 与 Retrieval 支持，含写工具 Agent 禁止）"));
                continue;
            }

            if (policy.ValueKind != JsonValueKind.Object
                || !policy.TryGetProperty("retryOn", out var retryOn)
                || retryOn.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                continue;
            }

            var valid = retryOn.ValueKind == JsonValueKind.Array
                && retryOn.GetArrayLength() is >= 1 and <= 2
                && retryOn.EnumerateArray().All(static item => item.ValueKind == JsonValueKind.String
                    && item.GetString() is { } code && RetryPolicy.AllowedRetryCodes.Contains(code));
            if (!valid)
            {
                context.Issues.Add(context.Issue(node.NodeId, "params.retryPolicy.retryOn", AiWorkflowCompileCodes.NodeParamRange,
                    "retryOn 必须是非空数组（最多 2 项），元素仅限 NODE_TIMEOUT 或 NODE_FAILED"));
            }
        }
    }
}
