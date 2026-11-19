using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RuoYi.Api.Contracts.Events;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Dtos;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Modules.Workflow.Controllers;

/// <summary>
/// 跨栈流程事件回调端点（Java 侧车 → .NET；docs §5.6/R16 过渡期能力）：
/// Java 流程引擎仍持权威时，把 ProcessEvent（业务单据状态变化）回写到 .NET 业务。
/// 匿名可达但必须携带共享密钥（Header），并按事件键幂等；报文不参与 XSS 改写。
/// </summary>
[ApiController]
[Route("workflow/callback")]
[AllowAnonymous]
[SkipXss]
public sealed class WorkflowCallbackController(IMediator mediator) : ControllerBase
{
    /// <summary>流程事件回调（POST /workflow/callback/processEvent；返回 true=已处理，false=重复投递）</summary>
    [HttpPost("processEvent")]
    public async Task<R<bool>> ProcessEvent([FromBody] ProcessCallbackBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new WorkflowCallbackCommand(
            body, Request.Headers[WorkflowCallbackHeaders.Secret].ToString()), ct));
}
