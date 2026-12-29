using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程表单库控制器（/workflow/form）：表单草稿的增删改查、发布/失效、复制新版本、
/// 字段元数据、已发布下拉与在线表单发起。
/// 运行时表单读取/办理仍在 /workflow/designer/execute/*（见 <see cref="FlowDesignerController"/>）。
/// 静态段路由必须声明在 <c>{id:long}</c> 之前。
/// </summary>
[ApiController]
[OperLog("表单库")]
[Route("workflow/form")]
[Authorize]
public sealed class FlowFormController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>表单库分页（GET /workflow/form/list）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询表单列表", Target = "表单")]
    [HttpGet("list")]
    [RequirePermission("workflow:form:list")]
    public async Task<R<PageResult<FlowFormVo>>> List([FromQuery] FlowFormQueryBo query, [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormPageQuery(page, query), ct));

    /// <summary>表单分类树（GET /workflow/form/category/tree；表单库左侧树与设计器选择，不参与发起页分组）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询表单分类树", Target = "表单分类")]
    [HttpGet("category/tree")]
    [RequirePermission("workflow:form:list")]
    public async Task<R<IReadOnlyList<FlowCategoryTreeVo>>> CategoryTree(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormCategoryTreeQuery(), ct));

    /// <summary>新增表单分类（POST /workflow/form/category）</summary>
    [HttpPost("category")]
    [OperLog("表单库", BusinessType.Insert, Action = "新增表单分类", Target = "表单分类")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:category:add")]
    public async Task<R<object?>> AddCategory([FromBody] FlowFormCategoryBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddFlowFormCategoryCommand(body), ct));

    /// <summary>修改表单分类（PUT /workflow/form/category）</summary>
    [HttpPut("category")]
    [OperLog("表单库", BusinessType.Update, Action = "修改表单分类", Target = "表单分类")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:category:edit")]
    public async Task<R<object?>> EditCategory([FromBody] FlowFormCategoryBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateFlowFormCategoryCommand(body), ct));

    /// <summary>删除表单分类（DELETE /workflow/form/category/{id}）</summary>
    [HttpDelete("category/{id:long}")]
    [OperLog("表单库", BusinessType.Delete, Action = "删除表单分类", Target = "表单分类", TargetRouteKey = "id")]
    [RequirePermission("workflow:form:category:remove")]
    public async Task<R<object?>> RemoveCategory(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteFlowFormCategoryCommand(id), ct));

    /// <summary>已发布表单（GET /workflow/form/published；设计器/选择场景；单据页表单下拉共用）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询已发布表单", Target = "表单")]
    [HttpGet("published")]
    [RequirePermission("workflow:form:list", "workflow:form:data:list")]
    public async Task<R<IReadOnlyList<FlowFormVo>>> Published(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetPublishedFlowFormQuery(), ct));

    /// <summary>已登记的表单远程数据源（GET /workflow/form/options；设计器只显示 sourceKey）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询表单数据源", Target = "表单数据源")]
    [HttpGet("options")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:form:list", "workflow:form:query", "workflow:task:start")]
    public async Task<R<IReadOnlyList<RemoteOptionSourceInfo>>> OptionSources(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetRemoteFormOptionSourcesQuery(), ct));

    /// <summary>读取远程数据源选项（GET /workflow/form/options/{sourceKey}；设计器预览与运行期共用）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "读取表单数据源选项", Target = "表单数据源",
        IsSaveResponseData = false)]
    [HttpGet("options/{sourceKey}")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:form:query", "workflow:form:data:list", "workflow:task:list", "workflow:task:edit",
        "workflow:task:start")]
    public async Task<R<IReadOnlyList<RemoteOptionItem>>> Options(string sourceKey, CancellationToken ct)
    {
        var parameters = Request.Query
            .Where(pair => !string.IsNullOrEmpty(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        return R.Ok(await mediator.Send(new GetRemoteFormOptionsQuery(sourceKey, parameters), ct));
    }

    /// <summary>当前用户可发起的流程（GET /workflow/form/startable）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询可发起流程", Target = "表单")]
    [HttpGet("startable")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:task:start")]
    public async Task<R<IReadOnlyList<StartableDefinitionVo>>> Startable(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetStartableFormDefinitionsQuery(), ct));

    /// <summary>按已发布定义读取发起表单（GET /workflow/form/startable/{definitionId}）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询流程发起表单", Target = "表单", TargetRouteKey = "definitionId")]
    [HttpGet("startable/{definitionId:long}")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("workflow:task:start")]
    public async Task<R<FlowFormVo>> StartableForm(long definitionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetStartableDefinitionFormQuery(definitionId), ct));

    /// <summary>发起前流程预览（GET /workflow/form/startable/{definitionId}/preview；只读脱敏，不产生实例）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "预览流程发起", Target = "流程定义", TargetRouteKey = "definitionId")]
    [HttpGet("startable/{definitionId:long}/preview")]
    [ClientAccess("admin,biz", "pc")]
    [RequirePermission("workflow:task:start")]
    public async Task<R<DefJson>> StartablePreview(long definitionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetStartableFlowPreviewQuery(definitionId), ct));

    /// <summary>在线表单发起（POST /workflow/form/start）</summary>
    [HttpPost("start")]
    [ClientAccess("admin,biz", "pc,app")]
    [RepeatSubmit(UseIdempotencyKey = true)]
    [RequirePermission("workflow:task:start")]
    [OperLog("表单库", BusinessType.Insert, Action = "表单发起流程", Target = "流程实例")]
    public async Task<R<FlowStartVo>> Start([FromBody] OnlineFormStartBo body,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => R.Ok(await mediator.Send(new StartOnlineFormFlowCommand(body,
            FlowTaskWriteCoordinator.NormalizeIdempotencyKey(idempotencyKey)), ct));

    /// <summary>单据统计概览（GET /workflow/form/data/statistics；总数 + 状态分布，数据权限内）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "统计单据数据", Target = "表单单据")]
    [HttpGet("data/statistics")]
    [RequirePermission("workflow:form:data:list")]
    public async Task<R<FlowFormDataStatisticsVo>> DataStatistics([FromQuery] long? formId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormDataStatisticsQuery(formId), ct));

    /// <summary>单据详情（GET /workflow/form/data/{dataId}；数据范围 + 实例参与人双重校验）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询单据详情", Target = "表单单据", TargetRouteKey = "dataId")]
    [HttpGet("data/{dataId:long}")]
    [RequirePermission("workflow:form:data:query")]
    public async Task<R<FlowFormDataDetailVo>> DataDetail(long dataId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormDataDetailQuery(dataId), ct));

    /// <summary>单据分页（GET /workflow/form/{id}/data/list；按表单 + 数据权限，状态由实例派生）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询单据列表", Target = "表单单据", TargetRouteKey = "id")]
    [HttpGet("{id:long}/data/list")]
    [RequirePermission("workflow:form:data:list")]
    public async Task<R<PageResult<FlowFormDataVo>>> DataList(long id, [FromQuery] FlowFormDataQueryBo query,
        [FromQuery] PageQuery page, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormDataPageQuery(id, page, query), ct));

    /// <summary>单据导出（POST /workflow/form/{id}/data/export；动态列，超上限直接拒绝）</summary>
    [HttpPost("{id:long}/data/export")]
    [OperLog("表单库", BusinessType.Export, Action = "导出单据数据", Target = "表单", TargetRouteKey = "id",
        IsSaveResponseData = false)]
    [RequirePermission("workflow:form:data:export")]
    public async Task<FileContentResult> DataExport(long id, [FromQuery] FlowFormDataQueryBo query,
        CancellationToken ct)
    {
        var export = await mediator.Send(new GetFlowFormDataExportQuery(id, query), ct);
        var content = await excelExporter.ExportDynamicAsync(export.Headers, export.Rows, "单据数据", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("单据数据"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>表单引用清单（GET /workflow/form/{id}/references；失效/删除前展示）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询表单引用", Target = "表单", TargetRouteKey = "id")]
    [HttpGet("{id:long}/references")]
    [RequirePermission("workflow:form:query")]
    public async Task<R<FlowFormReferencesVo>> References(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormReferencesQuery(id), ct));

    /// <summary>表单版本历史（GET /workflow/form/{id}/versions；详情页版本列表）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询表单版本", Target = "表单", TargetRouteKey = "id")]
    [HttpGet("{id:long}/versions")]
    [RequirePermission("workflow:form:query")]
    public async Task<R<IReadOnlyList<FlowFormVersionVo>>> Versions(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormVersionHistoryQuery(id), ct));

    /// <summary>表单详情（GET /workflow/form/{id}）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询表单详情", Target = "表单", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:form:query")]
    public async Task<R<FlowFormVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormQuery(id), ct));

    /// <summary>表单结构 AI 生成（POST /workflow/form/ai/schema；结果需前端确认后保存）</summary>
    [HttpPost("ai/schema")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:edit")]
    [OperLog("表单库", BusinessType.Other, Action = "AI生成表单结构", Target = "表单", IsSaveResponseData = false)]
    public async Task<R<FlowFormAiSchemaVo>> AiSchema([FromQuery] long? formId,
        [FromBody] FlowFormAiSchemaBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new GenerateFormSchemaCommand(formId, body), ct));

    /// <summary>读取表单内容（GET /workflow/form/{id}/content）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询表单内容", Target = "表单", TargetRouteKey = "id")]
    [HttpGet("{id:long}/content")]
    [RequirePermission("workflow:form:query")]
    public async Task<R<string?>> GetContent(long id, CancellationToken ct)
    {
        var form = await mediator.Send(new GetFlowFormQuery(id), ct);
        return R.Ok(form?.FormContent);
    }

    /// <summary>保存表单内容（PUT /workflow/form/{id}/content；仅草稿）</summary>
    [HttpPut("{id:long}/content")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:edit")]
    [OperLog("表单库", BusinessType.Update, Action = "保存表单内容", Target = "表单", TargetRouteKey = "id")]
    public async Task<R<object?>> SaveContent(long id, [FromBody] FlowFormContentBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new SaveFormContentCommand(new FlowFormContentBo
        {
            Id = id,
            FormContent = body.FormContent
        }), ct));

    /// <summary>表单字段元数据（GET /workflow/form/{id}/fields；字段权限下拉与单据动态列共用）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询表单字段", Target = "表单", TargetRouteKey = "id")]
    [HttpGet("{id:long}/fields")]
    [RequirePermission("workflow:form:query", "workflow:form:data:list", "workflow:definition:query")]
    public async Task<R<IReadOnlyList<WorkflowFieldDescriptor>>> Fields(long id,
        [FromQuery] long? versionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormFieldsQuery(id, versionId), ct));

    /// <summary>精确版本内容（GET /workflow/form/{id}/version/{versionId}）</summary>
    [OperLog("表单库", BusinessType.Query, Action = "查询表单版本内容", Target = "表单版本", TargetRouteKey = "versionId")]
    [HttpGet("{id:long}/version/{versionId:long}")]
    [RequirePermission("workflow:form:query", "workflow:definition:query")]
    public async Task<R<WorkflowFormDesignVo>> Version(long id, long versionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowFormVersionDesignQuery(id, versionId), ct));

    /// <summary>新增表单草稿（POST /workflow/form）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:form:add")]
    [OperLog("表单库", BusinessType.Insert, Action = "新增表单", Target = "表单")]
    public async Task<R<long>> Add([FromBody] FlowFormBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddFlowFormCommand(body), ct));

    /// <summary>修改表单基础信息（PUT /workflow/form；仅草稿）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:form:edit")]
    [OperLog("表单库", BusinessType.Update, Action = "修改表单", Target = "表单")]
    public async Task<R<bool>> Edit([FromBody] FlowFormBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateFlowFormCommand(body), ct));

    /// <summary>批量删除表单草稿（DELETE /workflow/form/{ids}）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("workflow:form:remove")]
    [OperLog("表单库", BusinessType.Delete, Action = "删除表单", Target = "表单", TargetRouteKey = "ids")]
    public async Task<R<int>> Remove([FromRoute] long[] ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteFlowFormCommand(ids), ct));

    /// <summary>发布表单（PUT /workflow/form/publish/{id}）</summary>
    [HttpPut("publish/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:publish")]
    [OperLog("表单库", BusinessType.Update, Action = "发布表单", Target = "表单", TargetRouteKey = "id")]
    public async Task<R<bool>> Publish(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new PublishFlowFormCommand(id), ct));

    /// <summary>失效表单（PUT /workflow/form/invalid/{id}；被引用时拒绝）</summary>
    [HttpPut("invalid/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:publish")]
    [OperLog("表单库", BusinessType.Update, Action = "作废表单", Target = "表单", TargetRouteKey = "id")]
    public async Task<R<bool>> Invalid(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new InvalidateFlowFormCommand(id), ct));

    /// <summary>复制为新版本草稿（POST /workflow/form/copy/{id}）</summary>
    [HttpPost("copy/{id:long}")]
    [RepeatSubmit]
    [RequirePermission("workflow:form:copy")]
    [OperLog("表单库", BusinessType.Insert, Action = "复制表单", Target = "表单", TargetRouteKey = "id")]
    public async Task<R<long>> Copy(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new CopyFlowFormCommand(id), ct));
}
