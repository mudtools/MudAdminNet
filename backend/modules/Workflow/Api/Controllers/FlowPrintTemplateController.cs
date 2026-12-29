using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 打印模板控制器（/workflow/print-templates）：模板绑定表单版本，占位符经字段映射取值，
/// 渲染由 <c>IDocumentRenderer</c> 完成（Word/HTML → PDF；Word 可导出 DOCX）。
/// 静态段路由必须声明在 <c>{id:long}</c> 之前。
/// </summary>
[ApiController]
[OperLog("打印模板")]
[Route("workflow/print-templates")]
[Authorize]
public sealed class FlowPrintTemplateController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询打印模板（GET /workflow/print-templates/list）</summary>
    [OperLog("打印模板", BusinessType.Query, Action = "查询打印模板列表", Target = "打印模板")]
    [HttpGet("list")]
    [RequirePermission("workflow:print:list")]
    public async Task<R<PageResult<FlowPrintTemplateVo>>> List([FromQuery] PageQuery page,
        [FromQuery] string? keyword, [FromQuery] long? formId, [FromQuery] long? formVersionId,
        [FromQuery] int? enabled, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowPrintTemplatePageQuery(page, keyword, formId, formVersionId,
            enabled), ct));

    /// <summary>获取打印模板详情（GET /workflow/print-templates/{id}）</summary>
    [OperLog("打印模板", BusinessType.Query, Action = "查询打印模板详情", Target = "打印模板", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:print:query")]
    public async Task<R<FlowPrintTemplateVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowPrintTemplateQuery(id), ct));

    /// <summary>新增打印模板（POST /workflow/print-templates）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:print:add")]
    [OperLog("打印模板", BusinessType.Insert, Action = "新增打印模板", Target = "打印模板")]
    public async Task<R<long>> Add([FromBody] FlowPrintTemplateBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddFlowPrintTemplateCommand(body), ct));

    /// <summary>修改打印模板（PUT /workflow/print-templates）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:print:edit")]
    [OperLog("打印模板", BusinessType.Update, Action = "修改打印模板", Target = "打印模板")]
    public async Task<R<object?>> Edit([FromBody] FlowPrintTemplateBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateFlowPrintTemplateCommand(body), ct));

    /// <summary>批量删除打印模板（DELETE /workflow/print-templates/{ids}；逻辑删除）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("workflow:print:remove")]
    [OperLog("打印模板", BusinessType.Delete, Action = "删除打印模板", Target = "打印模板", TargetRouteKey = "ids")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteFlowPrintTemplateCommand(IdListUtils.ParseLongIds(ids)), ct));

    /// <summary>按单据渲染打印模板（POST /workflow/print-templates/{id}/render）</summary>
    [HttpPost("{id:long}/render")]
    [RepeatSubmit]
    [RequirePermission("workflow:print:render")]
    [OperLog("打印模板", BusinessType.Other, Action = "渲染打印模板", Target = "打印模板", TargetRouteKey = "id",
        IsSaveResponseData = false)]
    public async Task<FileContentResult> Render(long id, [FromBody] FlowPrintRenderBo body, CancellationToken ct)
    {
        var result = await mediator.Send(new RenderFlowPrintTemplateQuery(id, body ?? new FlowPrintRenderBo()), ct);
        return File(result.Content,
            string.IsNullOrWhiteSpace(result.ContentType) ? "application/octet-stream" : result.ContentType,
            result.FileName);
    }

    /// <summary>模板引擎选项（GET /workflow/print-templates/engines；上传页提示扩展名）</summary>
    [OperLog("打印模板", BusinessType.Query, Action = "查询模板引擎", Target = "打印模板")]
    [HttpGet("engines")]
    [RequirePermission("workflow:print:list")]
    public R<IReadOnlyList<string>> Engines()
    {
        Response.StatusCode = StatusCodes.Status200OK;
        return R.Ok<IReadOnlyList<string>>(PrintTemplateEngine.All);
    }
}
