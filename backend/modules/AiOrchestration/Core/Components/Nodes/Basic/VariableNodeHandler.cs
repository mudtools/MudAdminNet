using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// 变量赋值节点：渲染 valueTemplate 并按声明类型归一化后写入画布，供下游模板/条件引用。
/// </summary>
public sealed class VariableNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Variable;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
    {
        var assignments = AiNodeParams.AssignmentParam(context.Node, "assignments")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                "Variable 节点缺少 assignments");

        var applied = new List<AiVariableAssignment>();
        foreach (var assignment in assignments)
        {
            if (assignment.Name.Length == 0)
            {
                continue;
            }

            var rendered = await context.RenderAsync(assignment.ValueTemplate, ct).ConfigureAwait(false);
            var value = AiJsonValue.FromTyped(assignment.Type, rendered);
            context.Canvas.SetVariable(assignment.Name, value);
            applied.Add(new AiVariableAssignment(assignment.Name, value));
        }

        return new AiNodeExecutionData(string.Empty, Assignments: applied);
    }
}
