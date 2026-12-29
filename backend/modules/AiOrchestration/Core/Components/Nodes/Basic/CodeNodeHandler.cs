using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// 代码节点：把 lang/script/timeout 组装为 <c>execute_code</c> 工具调用，
/// 与 Tool 节点共用同一工具端口，因而同样经过授权、护栏、审计与结果脱敏。
/// <para>沙箱未启用时由编译器在保存/发布期拒绝（<c>SANDBOX_DISABLED</c>），运行期兜底由工具源不可见处理。</para>
/// </summary>
public sealed class CodeNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Code;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context,
        CancellationToken ct = default)
    {
        var node = context.Node;
        var lang = node.StringParam("lang")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed, "Code 节点缺少 lang");

        var script = await context.RenderAsync(node.StringParam("script") ?? string.Empty, ct)
            .ConfigureAwait(false);
        var timeout = node.IntParam("timeoutSeconds");
        var arguments = JsonSerializer.Serialize(new
        {
            language = lang,
            script,
            timeoutSeconds = timeout
        }, JsonDefaults.Web);

        var result = await context.Run.Ports.Tool.InvokeAsync(
            new AiToolInvokeRequest(context.Call, AiSandboxToolNames.ExecuteCode, arguments), ct)
            .ConfigureAwait(false);

        var content = AiNodeParams.BoolParam(node, "maskResult") == true
            ? await context.MaskAsync(result.Content, ct).ConfigureAwait(false)
            : result.Content;
        return new AiNodeExecutionData(content, PendingAction: result.PendingAction,
            Suspend: null);
    }
}
