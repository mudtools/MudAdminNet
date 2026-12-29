using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using System.Text;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程定义控制器（/workflow/definition 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;（导出/导入文件下载返回 FileResult 豁免）；
/// 发布/复制/导入的结构校验与版本规则在 Application/Domain 层（源 warm-flow DefServiceImpl 语义）。
/// </summary>
[ApiController]
[OperLog("流程定义")]
[Route("workflow/definition")]
[Authorize]
public sealed class FlowDefinitionController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询已发布的流程定义（GET /workflow/definition/list）</summary>
    [OperLog("流程定义", BusinessType.Query, Action = "查询已发布定义", Target = "流程定义")]
    [HttpGet("list")]
    [RequirePermission("workflow:definition:list")]
    public async Task<R<PageResult<FlowDefinitionVo>>> List([FromQuery] FlowDefinitionBo definition,
        [FromQuery] PageQuery page, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowDefinitionPageQuery(page, definition.FlowCode, definition.FlowName,
            definition.Category, false, keyword), ct));

    /// <summary>分页查询未发布/已失效的流程定义（GET /workflow/definition/unPublishList）</summary>
    [OperLog("流程定义", BusinessType.Query, Action = "查询未发布定义", Target = "流程定义")]
    [HttpGet("unPublishList")]
    [RequirePermission("workflow:definition:list")]
    public async Task<R<PageResult<FlowDefinitionVo>>> UnPublishList([FromQuery] FlowDefinitionBo definition,
        [FromQuery] PageQuery page, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowDefinitionPageQuery(page, definition.FlowCode, definition.FlowName,
            definition.Category, true, keyword), ct));

    /// <summary>同一流程编码的历史版本（GET /workflow/definition/getHisListByKey/{flowCode}）</summary>
    [OperLog("流程定义", BusinessType.Query, Action = "查询历史版本", Target = "流程定义", TargetRouteKey = "flowCode")]
    [HttpGet("getHisListByKey/{flowCode}")]
    [RequirePermission("workflow:definition:list")]
    public async Task<R<IReadOnlyList<FlowDefinitionVo>>> History([FromRoute] string flowCode, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowDefinitionHistoryQuery(flowCode), ct));

    /// <summary>查询流程定义的直接发起授权与分类继承（GET /workflow/definition/{id}/grants）</summary>
    [OperLog("流程定义", BusinessType.Query, Action = "查询流程发起授权", Target = "流程定义", TargetRouteKey = "id")]
    [HttpGet("{id:long}/grants")]
    [RequirePermission("workflow:definition:scope")]
    public async Task<R<ResourceGrantConfigVo>> GetGrants(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowDefinitionGrantsQuery(id), ct));

    /// <summary>全量保存流程定义的直接发起授权（PUT /workflow/definition/{id}/grants）</summary>
    [HttpPut("{id:long}/grants")]
    [RepeatSubmit]
    [RequirePermission("workflow:definition:scope")]
    [OperLog("流程定义", BusinessType.Grant, Action = "配置流程发起授权", Target = "流程定义", TargetRouteKey = "id")]
    public async Task<R<long>> SaveGrants(long id, [FromBody] SaveResourceGrantsBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new SaveFlowDefinitionGrantsCommand(id, body), ct));

    /// <summary>获取流程定义详情（GET /workflow/definition/{id}）</summary>
    [OperLog("流程定义", BusinessType.Query, Action = "查询定义详情", Target = "流程定义", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:definition:query")]
    public async Task<R<FlowDefinitionVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowDefinitionQuery(id), ct));

    /// <summary>新增流程定义（POST /workflow/definition；按 flowCode 生成新版本）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:definition:add")]
    [OperLog("流程定义", BusinessType.Insert, Action = "新增流程定义", Target = "流程定义")]
    public async Task<R<long>> Add([FromBody] FlowDefinitionBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddFlowDefinitionCommand(body), ct));

    /// <summary>修改流程定义（PUT /workflow/definition；非空字段更新）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:definition:edit")]
    [OperLog("流程定义", BusinessType.Update, Action = "修改流程定义", Target = "流程定义")]
    public async Task<R<bool>> Edit([FromBody] FlowDefinitionBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateFlowDefinitionCommand(body), ct));

    /// <summary>发布流程定义（PUT /workflow/definition/publish/{id}）</summary>
    [HttpPut("publish/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:definition:publish")]
    [OperLog("流程定义", BusinessType.Update, Action = "发布流程定义", Target = "流程定义", TargetRouteKey = "id")]
    public async Task<R<bool>> Publish(long id, [FromBody] PublishFlowDefinitionBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new PublishFlowDefinitionCommand(id, body), ct));

    /// <summary>取消发布（PUT /workflow/definition/unPublish/{id}；已产生实例时禁止）</summary>
    [HttpPut("unPublish/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:definition:publish")]
    [OperLog("流程定义", BusinessType.Update, Action = "取消发布", Target = "流程定义", TargetRouteKey = "id")]
    public async Task<R<bool>> UnPublish(long id, [FromBody] UnPublishFlowDefinitionBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UnPublishFlowDefinitionCommand(id, body.ExpectedRevision), ct));

    /// <summary>批量删除流程定义（DELETE /workflow/definition/{ids}，逗号分隔）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("workflow:definition:remove")]
    [OperLog("流程定义", BusinessType.Delete, Action = "删除流程定义", Target = "流程定义", TargetRouteKey = "ids")]
    public async Task<R<bool>> Remove([FromRoute] string ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteFlowDefinitionCommand(IdListUtils.ParseLongIds(ids)), ct));

    /// <summary>复制流程定义（POST /workflow/definition/copy/{id}；定义 + 节点 + 跳转整体复制并升版本）</summary>
    [HttpPost("copy/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:definition:copy")]
    [OperLog("流程定义", BusinessType.Insert, Action = "复制流程定义", Target = "流程定义", TargetRouteKey = "id")]
    public async Task<R<bool>> Copy(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new CopyFlowDefinitionCommand(id), ct));

    /// <summary>导入流程定义文件（POST /workflow/definition/importDef；DefJson 文本文件 + 分类）</summary>
    [HttpPost("importDef")]
    [RequirePermission("workflow:definition:import")]
    [OperLog("流程定义", BusinessType.Import, Action = "导入流程定义", Target = "流程定义")]
    public async Task<R<bool>> ImportDef([FromForm] IFormFile? file, [FromForm] string? category,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ServiceException("流程定义文件不能为空");
        }

        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8);
        var json = await reader.ReadToEndAsync(ct);
        return R.Ok(await mediator.Send(new ImportFlowDefinitionCommand(json, category), ct));
    }

    /// <summary>导出流程定义文件（POST /workflow/definition/exportDef/{id}；内容为 DefJson 文本，源端不加文件名）</summary>
    [HttpPost("exportDef/{id:long}")]
    [RequirePermission("workflow:definition:export")]
    [OperLog("流程定义", BusinessType.Export, Action = "导出流程定义", Target = "流程定义", TargetRouteKey = "id", IsSaveResponseData = false)]
    public async Task<FileContentResult> ExportDef(long id, CancellationToken ct)
    {
        var json = await mediator.Send(new GetFlowDefinitionJsonQuery(id), ct);
        return File(Encoding.UTF8.GetBytes(json), "application/text");
    }

    /// <summary>获取流程定义 JSON 字符串（GET /workflow/definition/xmlString/{id}）</summary>
    [OperLog("流程定义", BusinessType.Query, Action = "查询定义内容", Target = "流程定义", TargetRouteKey = "id")]
    [HttpGet("xmlString/{id:long}")]
    [RequirePermission("workflow:definition:query")]
    public async Task<R<string>> XmlString(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowDefinitionJsonQuery(id), ct));

    /// <summary>激活/挂起流程定义（PUT /workflow/definition/active/{id}?active=）</summary>
    [HttpPut("active/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:definition:active")]
    [OperLog("流程定义", BusinessType.Update, Action = "启停流程定义", Target = "流程定义", TargetRouteKey = "id")]
    public async Task<R<bool>> Active(long id, [FromQuery] bool active, CancellationToken ct)
        => R.Ok(await mediator.Send(new ActivateFlowDefinitionCommand(id, active), ct));

    /// <summary>设计态模拟运行（POST /workflow/definition/{id}/simulate；只读 dry-run）</summary>
    [HttpPost("{id:long}/simulate")]
    [RequirePermission("workflow:definition:query")]
    [OperLog("流程定义", BusinessType.Other, Action = "流程模拟", Target = "流程定义", TargetRouteKey = "id", IsSaveResponseData = false)]
    public async Task<R<WorkflowSimulationVo>> Simulate(long id, [FromBody] WorkflowSimulationBo? body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new SimulateFlowDefinitionQuery(id, body?.Variables), ct));

}
