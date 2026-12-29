using Mediator;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Ai;

/// <summary>
/// 发起提案执行器：只消费预检产出的载荷并复用既有发起命令链（事务/授权/事件/乐观锁），
/// 不重复实现任何业务规则；在线表单与无表单/业务表单走各自既有入口，保证与页面发起行为一致。
/// </summary>
public sealed class StartProcessActionExecutor(IMediator mediator) : IAiToolActionExecutor
{
    /// <inheritdoc />
    public string ToolKey => AiToolKeys.Business(AiWorkflowToolNames.StartProcessProposal);

    /// <inheritdoc />
    public async Task<AiToolActionResult> ExecuteAsync(string payloadJson, CancellationToken ct = default)
    {
        var payload = WorkflowStartPayload.Deserialize(payloadJson)
                      ?? throw new ServiceException("提案内容已损坏，请重新生成");

        if (payload.StartOnline && payload.DefinitionId is { } definitionId)
        {
            var online = await mediator.Send(new StartOnlineFormFlowCommand(new OnlineFormStartBo
            {
                DefinitionId = definitionId,
                ExpectedRevision = payload.ExpectedRevision,
                BusinessTitle = payload.BusinessTitle,
                FormData = payload.FormData is { } formData
                    ? new Dictionary<string, object?>(formData)
                    : new Dictionary<string, object?>()
            }), ct);
            return new AiToolActionResult(true, $"流程已发起，实例号 {online.ProcessInstanceId}",
                payload.BusinessCode);
        }

        if (string.IsNullOrWhiteSpace(payload.FlowCode))
        {
            throw new ServiceException("提案缺少流程编码，无法发起");
        }

        var started = await mediator.Send(new StartFlowCommand(new FlowStartBo
        {
            FlowCode = payload.FlowCode,
            ExpectedRevision = payload.ExpectedRevision,
            BusinessId = payload.BusinessId,
            BusinessCode = payload.BusinessCode,
            BusinessTitle = payload.BusinessTitle,
            Variables = new Dictionary<string, object?>(payload.Variables)
        }), ct);
        return new AiToolActionResult(true, $"流程已发起，实例号 {started.ProcessInstanceId}",
            payload.BusinessCode);
    }
}
