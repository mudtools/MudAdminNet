using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// 入口节点：把本轮 query / 附件 / 用户上下文注入画布 sys 命名空间，
/// 供下游模板与条件以 <c>sys.query</c>、<c>sys.userId</c> 等引用（FR-A.2）。
/// </summary>
public sealed class BeginNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Begin;

    /// <inheritdoc />
    public Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
    {
        var canvas = context.Canvas;
        canvas.SetVariable("sys:userId", AiJsonValue.FromScalar(context.Run.UserId));
        canvas.SetVariable("sys:userName", AiJsonValue.FromScalar(context.Run.UserName));
        canvas.SetVariable("sys:query", AiJsonValue.FromScalar(context.Query));
        canvas.SetVariable("sys:sessionId", AiJsonValue.FromScalar(context.Run.SessionId));
        canvas.SetVariable("sys:runKey", AiJsonValue.FromScalar(context.Run.RunKey));
        canvas.SetVariable("sys:agentId", AiJsonValue.FromScalar(context.Run.AgentId));
        canvas.SetVariable("sys:agentVersionId", AiJsonValue.FromScalar(context.Run.AgentVersionId));
        canvas.SetVariable("sys:source", AiJsonValue.FromScalar(context.Run.Source));

        return Task.FromResult(new AiNodeExecutionData(string.Empty, Terminal: false));
    }
}
