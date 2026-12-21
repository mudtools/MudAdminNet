using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Api.Contracts.TreeImport;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.ReadModels;

using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// 流程分类控制器（/workflow/category 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;（文件下载豁免）；权限码与源 @SaCheckPermission 一致；
/// 名称唯一/祖级链级联/删除前置校验在 Application/Domain 层。
/// </summary>
[ApiController]
[OperLog("流程分类")]
[Route("workflow/category")]
[Authorize]
public sealed class FlowCategoryController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IExportNaming exportNaming,
    IOptions<ExcelOptions> excelOptions) : ControllerBase
{
    /// <summary>分类导入模板表头与填写说明</summary>
    private static readonly IReadOnlyList<string> ImportHeaders = ["节点路径", "排序"];

    private static readonly IReadOnlyList<string> InstructionHeaders = ["项目", "说明"];

    private static readonly IReadOnlyList<IReadOnlyList<object?>> TemplateInstructions =
    [
        ["填写说明", ""],
        ["节点路径", "必填，用 / 分隔层级；根级只写名称"],
        ["自动补齐", "中间层未填写时按名称自动创建"],
        ["【补】标记", "段名以【补】开头表示该节点已存在，仅作为路径锚点，不重复创建"],
        ["排序", "选填，整数，同父下升序；留空按填写顺序自动编号"],
        ["约束", "单文件最多 1000 行；层级深度最多 8 层；同父同名不允许重复"]
    ];

    /// <summary>查询流程分类列表（GET /workflow/category/list；源端不分页，返回扁平列表）</summary>
    [OperLog("流程分类", BusinessType.Query, Action = "查询分类列表", Target = "流程分类")]
    [HttpGet("list")]
    [RequirePermission("workflow:category:list")]
    public async Task<R<IReadOnlyList<FlowCategoryVo>>> List([FromQuery] FlowCategoryBo category,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowCategoryListQuery(category.CategoryId, category.ParentId,
            category.CategoryName, keyword), ct));

    /// <summary>导出流程分类（POST /workflow/category/export；筛选条件走 query）</summary>
    [HttpPost("export")]
    [RequirePermission("workflow:category:export")]
    [OperLog("流程分类", BusinessType.Export, Action = "导出分类", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] FlowCategoryBo category, [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var rows = await mediator.Send(new GetFlowCategoryExportQuery(category.CategoryId, category.ParentId,
            category.CategoryName, keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "流程分类", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("流程分类"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>查询流程分类的直接发起授权（GET /workflow/category/{categoryId}/grants）</summary>
    [OperLog("流程分类", BusinessType.Query, Action = "查询分类发起授权", Target = "流程分类", TargetRouteKey = "categoryId")]
    [HttpGet("{categoryId:long}/grants")]
    [RequirePermission("workflow:definition:scope")]
    public async Task<R<ResourceGrantConfigVo>> GetGrants(long categoryId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowCategoryGrantsQuery(categoryId), ct));

    /// <summary>全量保存流程分类的直接发起授权（PUT /workflow/category/{categoryId}/grants）</summary>
    [HttpPut("{categoryId:long}/grants")]
    [RepeatSubmit]
    [RequirePermission("workflow:definition:scope")]
    [OperLog("流程分类", BusinessType.Grant, Action = "配置分类发起授权", Target = "流程分类", TargetRouteKey = "categoryId")]
    public async Task<R<long>> SaveGrants(long categoryId, [FromBody] SaveResourceGrantsBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new SaveFlowCategoryGrantsCommand(categoryId, body), ct));

    /// <summary>获取单个流程分类详情（GET /workflow/category/{categoryId}；含 parentName）</summary>
    [OperLog("流程分类", BusinessType.Query, Action = "查询分类详情", Target = "流程分类", TargetRouteKey = "categoryId")]
    [HttpGet("{categoryId:long}")]
    [RequirePermission("workflow:category:query")]
    public async Task<R<FlowCategoryVo?>> GetInfo(long categoryId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowCategoryQuery(categoryId), ct));

    /// <summary>新增流程分类（POST /workflow/category；同父级名称唯一 + 父分类必须存在）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:category:add")]
    [OperLog("流程分类", BusinessType.Insert, Action = "新增分类", Target = "流程分类")]
    public async Task<R<object?>> Add([FromBody] FlowCategoryBo body, CancellationToken ct)
    {
        await mediator.Send(new AddFlowCategoryCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改流程分类（PUT /workflow/category；名称唯一 + 上级不能自己 + 后代祖级链级联）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:category:edit")]
    [OperLog("流程分类", BusinessType.Update, Action = "修改分类", Target = "流程分类")]
    public async Task<R<object?>> Edit([FromBody] FlowCategoryBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateFlowCategoryCommand(body), ct);
        return R.Ok();
    }

    /// <summary>
    /// 删除流程分类（DELETE /workflow/category/{categoryId}）：
    /// 默认分类/存在下级/已绑定流程定义 → 警告码 601（源 R.warn）。
    /// </summary>
    [HttpDelete("{categoryId:long}")]
    [RequirePermission("workflow:category:remove")]
    [OperLog("流程分类", BusinessType.Delete, Action = "删除分类", Target = "流程分类", TargetRouteKey = "categoryId")]
    public async Task<R<object?>> Remove(long categoryId, CancellationToken ct)
    {
        await mediator.Send(new DeleteFlowCategoryCommand(categoryId), ct);
        return R.Ok();
    }

    /// <summary>获取流程分类树（GET /workflow/category/categoryTree；源端无权限注解，仅要求登录）</summary>
    [OperLog("流程分类", BusinessType.Query, Action = "查询分类树", Target = "流程分类")]
    [HttpGet("categoryTree")]
    public async Task<R<IReadOnlyList<FlowCategoryTreeVo>>> CategoryTree([FromQuery] FlowCategoryBo category,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetFlowCategoryTreeQuery(category.CategoryId, category.ParentId,
            category.CategoryName), ct));

    /// <summary>下载流程分类树导入模板（GET /workflow/category/import/template）</summary>
    [OperLog("流程分类", BusinessType.Export, Action = "下载分类导入模板", Target = "流程分类",
        IsSaveResponseData = false)]
    [HttpGet("import/template")]
    [RequirePermission("workflow:category:add")]
    public async Task<FileContentResult> ImportTemplate(CancellationToken ct)
    {
        var content = await excelExporter.ExportSheetsAsync(
            [("分类数据", ImportHeaders, Array.Empty<IReadOnlyList<object?>>()),
             ("填写说明", InstructionHeaders, TemplateInstructions)],
            "流程分类导入模板", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("流程分类导入模板"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>导出当前分类树为导入底稿（GET /workflow/category/import/tree-template；可直接改后回传）</summary>
    [OperLog("流程分类", BusinessType.Export, Action = "导出分类树底稿", Target = "流程分类",
        IsSaveResponseData = false)]
    [HttpGet("import/tree-template")]
    [RequirePermission("workflow:category:add")]
    public async Task<FileContentResult> TreeTemplate(CancellationToken ct)
    {
        var list = await mediator.Send(new GetFlowCategoryListQuery(null, null, null, null), ct);
        var byId = list.ToDictionary(static item => item.CategoryId);

        var rows = list
            .OrderBy(static item => item.OrderNum)
            .ThenBy(static item => item.CategoryId)
            .Select(item => BuildTreeRow(item, byId))
            .ToList();

        var content = await excelExporter.ExportSheetsAsync(
            [("分类数据", ImportHeaders, rows),
             ("填写说明", InstructionHeaders, TemplateInstructions)],
            "流程分类树底稿", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("流程分类树底稿"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>由祖级关系拼出完整节点路径；祖先缺失时退化为已遍历部分，避免整表导出失败。</summary>
    private static IReadOnlyList<object?> BuildTreeRow(FlowCategoryVo node,
        Dictionary<long, FlowCategoryVo> byId)
    {
        var segments = new List<string>();
        var current = node;
        for (var guard = 0; guard <= TreeImportLimits.MaxDepth; guard++)
        {
            segments.Add(current.CategoryName ?? string.Empty);
            if (current.ParentId == 0 || !byId.TryGetValue(current.ParentId, out var parent))
            {
                break;
            }

            current = parent;
        }

        segments.Reverse();
        return [string.Join(TreeImportParser.Separator, segments), node.OrderNum];
    }

    /// <summary>解析流程分类导入文件（POST /workflow/category/import/parse；只预览不落库）</summary>
    [HttpPost("import/parse")]
    [RequirePermission("workflow:category:add")]
    [OperLog("流程分类", BusinessType.Import, Action = "解析分类导入文件", Target = "流程分类")]
    public async Task<R<TreeImportPreviewVo>> Parse(IFormFile? file, CancellationToken ct)
    {
        var content = await ReadImportFileAsync(file, ct);
        return R.Ok(await mediator.Send(new PreviewFlowCategoryImportCommand(content), ct));
    }

    /// <summary>解析文本粘贴的分类路径（POST /workflow/category/import/parse-text）</summary>
    [HttpPost("import/parse-text")]
    [RequirePermission("workflow:category:add")]
    [OperLog("流程分类", BusinessType.Import, Action = "解析分类路径文本", Target = "流程分类")]
    public async Task<R<TreeImportPreviewVo>> ParseText([FromBody] TreeImportTextBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new PreviewFlowCategoryImportTextCommand(body.Text), ct));

    /// <summary>导入流程分类树（POST /workflow/category/import；整批事务，任一行不合法则全部回滚）</summary>
    [HttpPost("import")]
    [RequirePermission("workflow:category:add")]
    [RepeatSubmit]
    [OperLog("批量导入流程分类", BusinessType.Import, Action = "导入分类", Target = "流程分类")]
    public async Task<R<TreeImportResultVo>> Import(IFormFile? file, CancellationToken ct)
    {
        var content = await ReadImportFileAsync(file, ct);
        return R.Ok(await mediator.Send(new ImportFlowCategoryTreeCommand(content), ct));
    }

    /// <summary>导入文本粘贴的分类路径（POST /workflow/category/import/text）</summary>
    [HttpPost("import/text")]
    [RequirePermission("workflow:category:add")]
    [RepeatSubmit]
    [OperLog("批量导入流程分类文本", BusinessType.Import, Action = "导入分类", Target = "流程分类")]
    public async Task<R<TreeImportResultVo>> ImportText([FromBody] TreeImportTextBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new ImportFlowCategoryTreeTextCommand(body.Text), ct));

    /// <summary>读取上传文件到内存（体积闸门在拷贝前，解析器内还有第二层）</summary>
    private async Task<byte[]> ReadImportFileAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ServiceException("请选择要导入的文件");
        }

        var limits = excelOptions.Value;
        if (file.Length > limits.MaxImportBytes)
        {
            throw new ServiceException($"导入文件不能超过 {limits.MaxImportBytesText}");
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}
