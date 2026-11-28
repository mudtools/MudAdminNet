using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程实例控制器（对应源 FlwInstanceController 的查询端点；写侧随办理引擎切片补齐）。
/// 契约：显式返回 R&lt;T&gt;（文件下载豁免）；权限码与源 @SaCheckPermission 一致。
/// </summary>
[ApiController]
[OperLog("流程实例")]
[Route("workflow/instance")]
[Authorize]
public sealed class FlowInstanceController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>运行中的流程实例（GET /workflow/instance/pageByRunning）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询运行中实例", Target = "流程实例")]
    [HttpGet("pageByRunning")]
    [RequirePermission("workflow:instance:list")]
    public async Task<R<PageResult<FlowInstanceVo>>> PageByRunning([FromQuery] FlowInstanceBo instance,
        [FromQuery] PageQuery page, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowInstancePageQuery(page, instance, FlowInstanceScope.Running), ct));

    /// <summary>已结束的流程实例（GET /workflow/instance/pageByFinish）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询已结束实例", Target = "流程实例")]
    [HttpGet("pageByFinish")]
    [RequirePermission("workflow:instance:list")]
    public async Task<R<PageResult<FlowInstanceVo>>> PageByFinish([FromQuery] FlowInstanceBo instance,
        [FromQuery] PageQuery page, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowInstancePageQuery(page, instance, FlowInstanceScope.Finished), ct));

    /// <summary>我发起的流程实例（GET /workflow/instance/pageByCurrent）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询我发起的实例", Target = "流程实例")]
    [HttpGet("pageByCurrent")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:instance:currentList")]
    public async Task<R<PageResult<FlowInstanceVo>>> PageByCurrent([FromQuery] FlowInstanceBo instance,
        [FromQuery] PageQuery page, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowInstancePageQuery(page, instance, FlowInstanceScope.Current), ct));

    /// <summary>
    /// 导出流程实例（POST /workflow/instance/export?type=；筛选条件走 query）：
    /// type=process_completed 导出已完成，其余按运行中，与页面切换同口径。
    /// </summary>
    [HttpPost("export")]
    [OperLog("流程实例", BusinessType.Export, Action = "导出流程实例", Target = "流程实例", IsSaveResponseData = false)]
    [RequirePermission("workflow:instance:export")]
    public async Task<FileContentResult> Export([FromQuery] FlowInstanceBo instance, [FromQuery] string? type,
        CancellationToken ct)
    {
        var scope = string.Equals(type, "process_completed", StringComparison.OrdinalIgnoreCase)
            ? FlowInstanceScope.Finished
            : FlowInstanceScope.Running;
        var rows = await mediator.Send(new GetFlowInstanceExportQuery(instance, scope), ct);
        var content = await excelExporter.ExportAsync(rows, "流程实例", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("流程实例"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>实例列表表单筛选选项（GET /workflow/instance/formOptions；定义级在线表单去重）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询表单筛选项", Target = "流程实例")]
    [HttpGet("formOptions")]
    [RequirePermission("workflow:instance:list")]
    public async Task<R<IReadOnlyList<FlowFormOptionVo>>> FormOptions(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowInstanceFormOptionsQuery(), ct));

    /// <summary>按业务 id 获取实例详情（GET /workflow/instance/getInfo/{businessId}）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询实例详情", Target = "流程实例", TargetRouteKey = "businessId")]
    [HttpGet("getInfo/{businessId}")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:instance:query")]
    public async Task<R<FlowInstanceVo?>> GetInfo([FromRoute] string businessId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowInstanceByBusinessIdQuery(businessId), ct));

    /// <summary>按业务 id 获取办理轨迹（GET /workflow/instance/flowHisTaskList/{businessId}）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询办理轨迹", Target = "流程实例", TargetRouteKey = "businessId")]
    [HttpGet("flowHisTaskList/{businessId}")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:instance:query")]
    public async Task<R<FlowHisTaskTimelineVo>> HisTaskListByBusinessId([FromRoute] string businessId,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowHisTaskTimelineQuery(null, businessId), ct));

    /// <summary>按实例 id 获取办理轨迹（GET /workflow/instance/flowHisTaskList?instanceId=&amp;businessId=）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询办理轨迹", Target = "流程实例")]
    [HttpGet("flowHisTaskList")]
    [RequirePermission("workflow:instance:query")]
    public async Task<R<FlowHisTaskTimelineVo>> HisTaskList([FromQuery] long? instanceId,
        [FromQuery] string? businessId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowHisTaskTimelineQuery(instanceId, businessId), ct));

    /// <summary>流程变量（GET /workflow/instance/instanceVariable/{instanceId}）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询流程变量", Target = "流程实例", TargetRouteKey = "instanceId")]
    [HttpGet("instanceVariable/{instanceId:long}")]
    [RequirePermission("workflow:instance:variableQuery")]
    public async Task<R<InstanceVariableVo>> InstanceVariable(long instanceId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetInstanceVariableQuery(instanceId), ct));

    /// <summary>撤销流程（PUT /workflow/instance/cancelProcessApply；仅发起人或管理员；方法对齐源端 PUT）</summary>
    [HttpPut("cancelProcessApply")]
    [RepeatSubmit]
    [RequirePermission("workflow:instance:cancel")]
    [OperLog("流程实例", BusinessType.Update, Action = "取消申请", Target = "流程实例")]
    public async Task<R<bool>> CancelProcessApply([FromBody] FlowCancelBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CancelFlowCommand(body), ct));

    /// <summary>作废流程（POST /workflow/instance/invalid）</summary>
    [HttpPost("invalid")]
    [RepeatSubmit]
    [RequirePermission("workflow:instance:invalid")]
    [OperLog("流程实例", BusinessType.Update, Action = "作废流程", Target = "流程实例")]
    public async Task<R<bool>> Invalid([FromBody] FlowInvalidBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new InvalidFlowCommand(body), ct));

    /// <summary>挂起/激活实例（PUT /workflow/instance/active/{instanceId}?active=）</summary>
    [HttpPut("active/{instanceId:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:instance:active")]
    [OperLog("流程实例", BusinessType.Update, Action = "启停流程实例", Target = "流程实例", TargetRouteKey = "instanceId")]
    public async Task<R<bool>> Active(long instanceId, [FromQuery] bool active, CancellationToken ct)
        => R.Ok(await mediator.Send(new ActivateFlowCommand(instanceId, active), ct));

    /// <summary>
    /// 复活已结束流程（POST /workflow/instance/revive；本端新增）：
    /// 已结束（完成/终止/作废）实例按指定节点或原节点重建待办，实例回到运行中。
    /// </summary>
    [HttpPost("revive")]
    [RepeatSubmit]
    [RequirePermission("workflow:instance:active")]
    [OperLog("流程实例", BusinessType.Update, Action = "复活流程实例", Target = "流程实例", TargetRouteKey = "instanceId")]
    public async Task<R<bool>> Revive([FromBody] FlowReviveBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new ReviveFlowInstanceCommand(body), ct));

    /// <summary>复活候选节点（GET /workflow/instance/getReviveNode/{instanceId}；实例所在定义的中间节点）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询复活节点", Target = "流程实例", TargetRouteKey = "instanceId")]
    [HttpGet("getReviveNode/{instanceId:long}")]
    [RequirePermission("workflow:instance:list")]
    public async Task<R<IReadOnlyList<WorkflowNodeVo>>> GetReviveNode(long instanceId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetReviveTargetNodesQuery(instanceId), ct));

    /// <summary>实例版本迁移选项（GET /workflow/instance/getMigrateInfo/{instanceId}；当前待办节点 + 同编码已发布版本）</summary>
    [OperLog("流程实例", BusinessType.Query, Action = "查询迁移选项", Target = "流程实例", TargetRouteKey = "instanceId")]
    [HttpGet("getMigrateInfo/{instanceId:long}")]
    [RequirePermission("workflow:instance:intervene")]
    public async Task<R<FlowMigrateInfoVo>> GetMigrateInfo(long instanceId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowMigrateInfoQuery(instanceId), ct));

    /// <summary>迁移实例版本（POST /workflow/instance/migrate；在途待办迁到同流程编码的已发布版本）</summary>
    [HttpPost("migrate")]
    [RepeatSubmit]
    [RequirePermission("workflow:instance:intervene")]
    [OperLog("流程实例", BusinessType.Update, Action = "迁移流程版本", Target = "流程实例", TargetRouteKey = "instanceId")]
    public async Task<R<bool>> Migrate([FromBody] FlowMigrateBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new MigrateFlowInstanceCommand(body), ct));

    /// <summary>更新流程变量（PUT /workflow/instance/updateVariable）</summary>
    [HttpPut("updateVariable")]
    [RepeatSubmit]
    [RequirePermission("workflow:instance:variable")]
    [OperLog("流程实例", BusinessType.Update, Action = "修改流程变量", Target = "流程实例")]
    public async Task<R<bool>> UpdateVariable([FromBody] FlowVariableBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateFlowVariableCommand(body), ct));

    /// <summary>按实例 id 批量删除（DELETE /workflow/instance/deleteByInstanceIds/{ids}；级联清理）</summary>
    [HttpDelete("deleteByInstanceIds/{ids}")]
    [RequirePermission("workflow:instance:remove")]
    [OperLog("流程实例", BusinessType.Delete, Action = "删除流程实例", Target = "流程实例", TargetRouteKey = "ids")]
    public async Task<R<bool>> DeleteByInstanceIds([FromRoute] string ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteFlowInstancesCommand(IdListUtils.ParseLongIds(ids)), ct));

    /// <summary>按业务 id 批量删除（DELETE /workflow/instance/deleteByBusinessIds/{businessIds}；级联清理）</summary>
    [HttpDelete("deleteByBusinessIds/{businessIds}")]
    [RequirePermission("workflow:instance:remove")]
    [OperLog("流程实例", BusinessType.Delete, Action = "按业务删除实例", Target = "流程实例", TargetRouteKey = "businessIds")]
    public async Task<R<bool>> DeleteByBusinessIds([FromRoute] string businessIds, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteFlowInstancesByBusinessIdsCommand(
            businessIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)), ct));

    /// <summary>按实例 id 批量删除已结束实例（DELETE /workflow/instance/deleteHisByInstanceIds/{ids}）</summary>
    [HttpDelete("deleteHisByInstanceIds/{ids}")]
    [RequirePermission("workflow:instance:remove")]
    [OperLog("流程实例", BusinessType.Delete, Action = "删除历史实例", Target = "流程实例", TargetRouteKey = "ids")]
    public async Task<R<bool>> DeleteHisByInstanceIds([FromRoute] string ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteHistoryFlowInstancesCommand(IdListUtils.ParseLongIds(ids)), ct));

}

