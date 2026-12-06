using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

/// <summary>
/// AI 工具治理控制器（docs/需求说明-05-AI.md）：
/// 管理端查看工具目录并按角色授权业务与 MCP 工具。授权表独立于菜单按钮权限，默认不授权、超管旁路。
/// </summary>
[ApiController]
[OperLog("AI 工具")]
[Route("ai/tool")]
[Authorize]
public sealed class AiToolController(IMediator mediator) : ControllerBase
{
    /// <summary>工具清单 + 可授权角色（GET /ai/tool/list）</summary>
    [HttpGet("list")]
    [OperLog("AI 工具", BusinessType.Query, Action = "查询工具清单", Target = "AI 工具",
        IsSaveResponseData = false)]
    [RequirePermission("ai:tool:list")]
    public async Task<R<AiToolListResult>> List(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiToolListQuery(), ct));

    /// <summary>保存工具授权（PUT /ai/tool/grant；覆盖式，空角色 = 仅超管可见）</summary>
    [HttpPut("grant")]
    [OperLog("AI 工具", BusinessType.Update, Action = "保存工具授权", Target = "AI 工具")]
    [RequirePermission("ai:tool:edit")]
    public async Task<R<object?>> Grant([FromBody] AiToolGrantRequest body, CancellationToken ct)
    {
        await mediator.Send(new SaveAiToolGrantCommand(body.ToolKey, body.RoleIds), ct);
        return R.Ok();
    }

    /// <summary>
    /// 确认 AI 文档提案（POST /ai/tool/action/{id}/confirm）：
    /// 只有提案归属者且具备文档上传权限才可能确认；实际写入复用文档中心生成命令。
    /// </summary>
    [HttpPost("action/{id:long}/confirm")]
    [ClientAccess("admin,biz", "pc,app")]
    [OperLog("AI 工具", BusinessType.Insert, Action = "确认文档提案", Target = "AI 工具")]
    [RequirePermission("document:document:upload")]
    public async Task<R<long>> ConfirmAction(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new ConfirmAiToolActionCommand(id), ct));

    /// <summary>取消 AI 文档提案（POST /ai/tool/action/{id}/cancel；仅 Pending 可取消）</summary>
    [HttpPost("action/{id:long}/cancel")]
    [ClientAccess("admin,biz", "pc,app")]
    [OperLog("AI 工具", BusinessType.Update, Action = "取消文档提案", Target = "AI 工具")]
    [RequirePermission("document:document:upload")]
    public async Task<R<bool>> CancelAction(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new CancelAiToolActionCommand(id), ct));
}
