using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Filters;
using MudAdmin.Application.AI;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;

namespace MudAdmin.Api.Controllers.AI;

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

    /// <summary>编排节点可选普通工具候选（GET /ai/tool/options；复用 ai:agent:query 权限）</summary>
    [HttpGet("options")]
    [OperLog("AI 工具", BusinessType.Query, Action = "查询编排可选工具", Target = "AI 工具",
        IsSaveResponseData = false)]
    [RequirePermission("ai:agent:query")]
    public async Task<R<AiToolOptionListResult>> Options(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiToolOptionsQuery(), ct));

    /// <summary>保存工具授权（PUT /ai/tool/grant；覆盖式，空角色 = 仅超管可见）</summary>
    [HttpPut("grant")]
    [OperLog("AI 工具", BusinessType.Update, Action = "保存工具授权", Target = "AI 工具")]
    [RequirePermission("ai:tool:edit")]
    public async Task<R<object?>> Grant([FromBody] AiToolGrantRequest body, CancellationToken ct)
    {
        await mediator.Send(new SaveAiToolGrantCommand(body.ToolKey, body.RoleIds), ct);
        return R.Ok();
    }

    /// <summary>批量调整工具授权（PUT /ai/tool/grants；差集增量语义）</summary>
    [HttpPut("grants")]
    [OperLog("AI 工具", BusinessType.Update, Action = "批量调整工具授权", Target = "AI 工具")]
    [RequirePermission("ai:tool:edit")]
    public async Task<R<AiToolGrantDeltaResult>> GrantsBatch(
        [FromBody] AiToolGrantDeltaRequest body, CancellationToken ct)
        => R.Ok(await mediator.Send(new ApplyAiToolGrantDeltaCommand(body.Items), ct));

    /// <summary>分页搜索可授权角色（GET /ai/tool/roles；仅启用角色）</summary>
    [HttpGet("roles")]
    [OperLog("AI 工具", BusinessType.Query, Action = "分页查询可授权角色", Target = "AI 工具",
        IsSaveResponseData = false)]
    [RequirePermission("ai:tool:list")]
    public async Task<R<PageResult<AiToolRoleOption>>> Roles(
        [FromQuery] string? keyword, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => R.Ok(await mediator.Send(new GetAiToolRoleOptionsQuery(keyword, pageNum, pageSize), ct));

    /// <summary>
    /// 确认 AI 提案（POST /ai/tool/action/{id}/confirm）：
    /// 权限按提案业务种类分流（文档上传 / 流程发起 / 待办办理），归属与状态校验在执行命令内完成。
    /// </summary>
    [HttpPost("action/{id:long}/confirm")]
    [ClientAccess("admin,biz", "pc,app")]
    [OperLog("AI 工具", BusinessType.Insert, Action = "确认AI提案", Target = "AI 工具")]
    [RequireAiToolActionPermission]
    public async Task<R<AiToolActionResult>> ConfirmAction(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new ConfirmAiToolActionCommand(id), ct));

    /// <summary>取消 AI 提案（POST /ai/tool/action/{id}/cancel；仅 Pending 可取消）</summary>
    [HttpPost("action/{id:long}/cancel")]
    [ClientAccess("admin,biz", "pc,app")]
    [OperLog("AI 工具", BusinessType.Update, Action = "取消AI提案", Target = "AI 工具")]
    [RequireAiToolActionPermission]
    public async Task<R<bool>> CancelAction(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new CancelAiToolActionCommand(id), ct));
}
