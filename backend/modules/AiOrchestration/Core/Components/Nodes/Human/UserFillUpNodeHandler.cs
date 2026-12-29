using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Human;

/// <summary>
/// 人工填表挂起：生成本轮表单快照并等待用户补全；恢复时校验必填并注入字段。
/// </summary>
public sealed class UserFillUpNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.UserFillUp;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context,
        CancellationToken ct = default)
    {
        var node = context.Node;
        var title = node.StringParam("formTitle")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                "UserFillUp 节点缺少 formTitle");

        var schema = node.StringParam("formSchemaJson");
        var required = AiNodeParams.StringArrayParam(node, "requiredFields") ?? [];

        // 恢复执行：注入用户提交内容后本节点即视为完成，不再二次挂起。
        if (context.ResumePayload is { } payload)
        {
            ValidateRequired(payload, required);
            foreach (var property in payload.EnumerateObject())
            {
                context.Canvas.SetVariable($"fillup:{node.NodeId}:{property.Name}", property.Value.Clone());
            }

            var replyTemplate = node.StringParam("replyTemplate");
            var content = string.IsNullOrEmpty(replyTemplate)
                ? $"{title} 已提交"
                : await context.RenderAsync(replyTemplate, ct).ConfigureAwait(false);
            return new AiNodeExecutionData(content,
                Terminal: AiNodeParams.BoolParam(node, "terminal") == true);
        }

        var suspend = new AiNodeSuspend(context.Run.RunId, context.Run.RunKey, node.NodeId, node.Type,
            AiOrchestrationRunCodes.UserFillUpAction, schema, null, required, title);

        return new AiNodeExecutionData(
            $"{AiOrchestrationRunCodes.UserFillUpAction}: {title}",
            Terminal: AiNodeParams.BoolParam(node, "terminal") == true,
            Suspend: suspend);
    }

    private static void ValidateRequired(JsonElement payload, IReadOnlyList<string> required)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.UserInputInvalid,
                "填表提交内容必须是 JSON 对象");
        }

        foreach (var field in required)
        {
            if (!payload.TryGetProperty(field, out var value)
                || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                || (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())))
            {
                throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.UserInputInvalid,
                    $"填表缺少必填字段：{field}");
            }
        }
    }
}
