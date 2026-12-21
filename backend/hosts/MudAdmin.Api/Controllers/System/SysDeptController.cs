using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.TreeImport;
using MudAdmin.Api.Filters;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.TreeImport;
using MudAdmin.SharedKernel.Utils;


using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.System;

/// <summary>
/// 部门控制器（/system/dept 路由 1:1 复刻）。
/// 契约：显式返回 R&lt;T&gt;；权限码与源 @SaCheckPermission 一致；
/// 数据范围/名称唯一/下级与用户岗位占用等规则在 Application/Domain 层。
/// </summary>
[ApiController]
[OperLog("部门管理")]
[Route("system/dept")]
[Authorize]
public sealed class SysDeptController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IExportNaming exportNaming,
    IOptions<ExcelOptions> excelOptions) : ControllerBase
{
    /// <summary>模板/说明表头与样例</summary>
    private static readonly IReadOnlyList<string> ImportHeaders =
        ["节点路径", "排序", "部门类别", "联系电话", "邮箱"];

    private static readonly IReadOnlyList<IReadOnlyList<object?>> TemplateInstructions =
    [
        ["填写说明", ""],
        ["节点路径", "必填，用 / 分隔层级；以 / 开头表示挂在根部门（租户）下"],
        ["自动补齐", "中间层未填写时按名称自动创建"],
        ["【补】标记", "段名以【补】开头表示该节点已存在，仅作为路径锚点，不重复创建"],
        ["排序", "选填，整数，同父下升序；留空按填写顺序自动编号"],
        ["部门类别", "选填，长度不超过 100"],
        ["联系电话", "选填，长度不超过 11"],
        ["邮箱", "选填，长度不超过 50"],
        ["约束", "单文件最多 1000 行；层级深度最多 8 层；同父同名不允许重复"]
    ];

    /// <summary>查询部门列表（GET /system/dept/list；源端不分页，返回扁平列表）</summary>
    [OperLog("部门管理", BusinessType.Query, Action = "查询部门列表", Target = "部门")]
    [HttpGet("list")]
    [RequirePermission("system:dept:list")]
    public async Task<R<IReadOnlyList<SysDeptVo>>> List(
        [FromQuery] SysDeptBo dept,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptListQuery(dept.DeptId, dept.ParentId, dept.DeptName,
            dept.DeptCategory, dept.Status, dept.BelongDeptId, QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    // 说明：源端 SysDeptController 无 /export 端点（部门为树形结构，前端不提供导出），故此处不实现。

    /// <summary>查询部门列表（排除指定节点及其后代；GET /system/dept/list/exclude/{deptId}）</summary>
    [OperLog("部门管理", BusinessType.Query, Action = "查询部门列表（排除节点）", Target = "部门", TargetRouteKey = "deptId")]
    [HttpGet("list/exclude/{deptId:long}")]
    [RequirePermission("system:dept:list")]
    public async Task<R<IReadOnlyList<SysDeptVo>>> ExcludeChild(long deptId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptExcludeChildQuery(deptId), ct));

    /// <summary>根据部门编号获取详细信息（GET /system/dept/{deptId}；含数据范围校验与 parentName）</summary>
    [OperLog("部门管理", BusinessType.Query, Action = "查询部门详情", Target = "部门", TargetRouteKey = "deptId")]
    [HttpGet("{deptId:long}")]
    [RequirePermission("system:dept:query")]
    public async Task<R<SysDeptVo?>> GetInfo(long deptId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptQuery(deptId), ct));

    /// <summary>新增部门（POST /system/dept；同父级名称唯一 + 父部门必须正常）</summary>
    [HttpPost]
    [RequirePermission("system:dept:add")]
    [OperLog("部门管理", BusinessType.Insert, Action = "新增部门", Target = "部门")]
    public async Task<R<object?>> Add([FromBody] SysDeptBo body, CancellationToken ct)
    {
        await mediator.Send(new AddSysDeptCommand(body), ct);
        return R.Ok();
    }

    /// <summary>修改部门（PUT /system/dept；数据范围 + 祖级列表级联 + 父级自动启用）</summary>
    [HttpPut]
    [RequirePermission("system:dept:edit")]
    [OperLog("部门管理", BusinessType.Update, Action = "修改部门", Target = "部门")]
    public async Task<R<object?>> Edit([FromBody] SysDeptBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysDeptCommand(body), ct);
        return R.Ok();
    }

    /// <summary>
    /// 删除部门（DELETE /system/dept/{deptId}）：
    /// 默认部门/存在下级/存在用户/存在岗位 → 警告码 601（源 R.warn）。
    /// </summary>
    [HttpDelete("{deptId:long}")]
    [RequirePermission("system:dept:remove")]
    [OperLog("部门管理", BusinessType.Delete, Action = "删除部门", Target = "部门", TargetRouteKey = "deptId")]
    public async Task<R<object?>> Remove(long deptId, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysDeptCommand(deptId), ct);
        return R.Ok();
    }

    /// <summary>部门选择框列表（GET /system/dept/optionselect；仅正常状态，deptIds 可选）</summary>
    [OperLog("部门管理", BusinessType.Query, Action = "查询部门选项", Target = "部门")]
    [HttpGet("optionselect")]
    [RequirePermission("system:dept:query")]
    public async Task<R<IReadOnlyList<SysDeptVo>>> Optionselect([FromQuery] long[]? deptIds, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysDeptOptionsQuery(deptIds), ct));

    /// <summary>下载部门树导入模板（GET /system/dept/import/template）</summary>
    [OperLog("部门管理", BusinessType.Export, Action = "下载部门导入模板", IsSaveResponseData = false)]
    [HttpGet("import/template")]
    [RequirePermission("system:dept:add")]
    public async Task<FileContentResult> ImportTemplate(CancellationToken ct)
    {
        var content = await excelExporter.ExportSheetsAsync(
            [("填写说明", TemplateInstructionsHeaders(), TemplateInstructions),
             ("部门数据", ImportHeaders, Array.Empty<IReadOnlyList<object?>>())],
            "部门导入模板", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("部门导入模板"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>导出当前部门树为导入底稿（GET /system/dept/import/tree-template；可直接改后回传）</summary>
    [OperLog("部门管理", BusinessType.Export, Action = "导出部门树底稿", IsSaveResponseData = false)]
    [HttpGet("import/tree-template")]
    [RequirePermission("system:dept:add")]
    public async Task<FileContentResult> TreeTemplate(CancellationToken ct)
    {
        var list = await mediator.Send(new GetSysDeptListQuery(null, null, null, null, null, null, null, null,
            null), ct);

        var byId = list.ToDictionary(static item => item.DeptId);
        var rows = list
            .OrderBy(static item => item.OrderNum)
            .ThenBy(static item => item.DeptId)
            .Select(item => BuildTreeRow(item, byId))
            .ToList();

        var content = await excelExporter.ExportSheetsAsync(
            [("填写说明", TemplateInstructionsHeaders(), TemplateInstructions),
             ("部门数据", ImportHeaders, rows)],
            "部门树底稿", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("部门树底稿"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>由祖级关系拼出完整节点路径；祖先缺失时退化为已遍历部分，避免整表导出失败。</summary>
    private static IReadOnlyList<object?> BuildTreeRow(SysDeptVo node, Dictionary<long, SysDeptVo> byId)
    {
        var segments = new List<string>();
        var current = node;
        for (var guard = 0; guard <= TreeImportLimits.MaxDepth; guard++)
        {
            segments.Add(current.DeptName ?? string.Empty);
            if (current.ParentId is not { } parentId || parentId == 0
                || !byId.TryGetValue(parentId, out var parent))
            {
                break;
            }

            current = parent;
        }

        segments.Reverse();
        return [string.Join(TreeImportParser.Separator, segments), node.OrderNum, node.DeptCategory,
            node.Phone, node.Email];
    }

    private static IReadOnlyList<string> TemplateInstructionsHeaders() => ["项目", "说明"];

    /// <summary>解析部门导入文件（POST /system/dept/import/parse；只预览不落库）</summary>
    [HttpPost("import/parse")]
    [RequirePermission("system:dept:add")]
    [OperLog("部门管理", BusinessType.Import, Action = "解析部门导入文件", Target = "部门")]
    public async Task<R<TreeImportPreviewVo>> Parse(IFormFile? file, CancellationToken ct)
    {
        var content = await ReadImportFileAsync(file, ct);
        return R.Ok(await mediator.Send(new PreviewSysDeptImportCommand(content), ct));
    }

    /// <summary>解析文本粘贴的部门路径（POST /system/dept/import/parse-text）</summary>
    [HttpPost("import/parse-text")]
    [RequirePermission("system:dept:add")]
    [OperLog("部门管理", BusinessType.Import, Action = "解析部门路径文本", Target = "部门")]
    public async Task<R<TreeImportPreviewVo>> ParseText([FromBody] TreeImportTextBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new PreviewSysDeptImportTextCommand(body.Text), ct));

    /// <summary>导入部门树（POST /system/dept/import；整批事务，任一行不合法则全部回滚）</summary>
    [HttpPost("import")]
    [RequirePermission("system:dept:add")]
    [RepeatSubmit]
    [OperLog("部门管理", BusinessType.Import, Action = "导入部门", Target = "部门")]
    public async Task<R<TreeImportResultVo>> Import(IFormFile? file, CancellationToken ct)
    {
        var content = await ReadImportFileAsync(file, ct);
        return R.Ok(await mediator.Send(new ImportSysDeptTreeCommand(content), ct));
    }

    /// <summary>导入文本粘贴的部门路径（POST /system/dept/import/text）</summary>
    [HttpPost("import/text")]
    [RequirePermission("system:dept:add")]
    [RepeatSubmit]
    [OperLog("部门管理", BusinessType.Import, Action = "导入部门路径文本", Target = "部门")]
    public async Task<R<TreeImportResultVo>> ImportText([FromBody] TreeImportTextBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new ImportSysDeptTreeTextCommand(body.Text), ct));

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
