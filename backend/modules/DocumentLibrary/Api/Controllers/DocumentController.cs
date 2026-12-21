using System.IO.Compression;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Api.Contracts.TreeImport;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.TreeImport;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.DocumentLibrary.Controllers;


/// <summary>
/// 文档中心是管理端/业务端/APP 三端共用的能力（frontend/packages/documents 同一套 URL 与类型）：
/// 缺省策略只放行 admin/pc，业务端与 APP 会被客户端域校验拒成 403「客户端域或设备类型不允许访问该接口」。
/// 具体数据范围与动作仍由 [RequirePermission] 与文档 ACL 决定，本特性只负责客户端入口放行。
/// </summary>
[ApiController]
[Route("document")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
public sealed class DocumentController(
    IMediator mediator,
    IHttpContextAccessor contextAccessor,
    IExcelExporter excelExporter,
    IExportNaming exportNaming,
    IOptions<ExcelOptions> excelOptions,
    IDictService dictService) : ControllerBase
{
    /// <summary>分类导入模板表头与填写说明</summary>
    private static readonly IReadOnlyList<string> CategoryImportHeaders =
        ["节点路径", "分类编码", "排序", "颜色", "图标", "描述"];

    private static readonly IReadOnlyList<string> CategoryInstructionHeaders = ["项目", "说明"];

    private static readonly IReadOnlyList<IReadOnlyList<object?>> CategoryTemplateInstructions =
    [
        ["填写说明", ""],
        ["节点路径", "必填，用 / 分隔层级；根级只写名称"],
        ["自动补齐", "中间层未填写时按名称自动创建"],
        ["【补】标记", "段名以【补】开头表示该节点已存在，仅作为路径锚点，不重复创建"],
        ["分类编码", "选填，留空自动生成（预览中回显）；全局唯一且忽略大小写"],
        ["排序", "选填，整数，同父下升序；留空按填写顺序自动编号"],
        ["颜色/图标/描述", "选填，长度上限 32 / 100 / 500"],
        ["约束", "单文件最多 1000 行；层级深度最多 8 层；同父同名不允许重复"]
    ];

    [HttpGet("list")]
    [RequirePermission("document:list")]
    [OperLog("查询文档列表", BusinessType.Query, Action = "查询", Target = "文档")]
    public async Task<R<PageResult<DocumentVo>>> List([FromQuery] DocumentPageQuery query, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentPageQuery(query), ct));

    [HttpGet("export")]
    [RequirePermission("document:list")]
    [OperLog("导出文档清单", BusinessType.Export, Action = "导出", Target = "文档")]
    public async Task<FileResult> ExportList([FromQuery] DocumentPageQuery query, CancellationToken ct)
    {
        query.PageNum = 1;
        query.PageSize = 10000;
        var data = await mediator.Send(new GetDocumentPageQuery(query), ct);
        var statusLabels = await dictService.GetAllDictAsync("document_status", ct);
        var rows = data.Rows.Select(a => new List<object?>
        {
            a.Code, a.Name, a.CategoryName, a.FileSuffix, a.FileSize,
            statusLabels.GetValueOrDefault(a.Status, a.Status),
            a.OwnerName, a.CreateTime,
            a.UpdateTime
        }).ToList();
        var bytes = await excelExporter.ExportDynamicAsync(
            ["编码", "文档名称", "分类", "文件类型", "大小(字节)", "状态", "所有者", "创建时间", "更新时间"], rows,
            "文档清单", ct);
        return ExcelFile(bytes, "文档清单");
    }

    [HttpGet("{id:long}")]
    [RequirePermission("document:list")]
    [OperLog("查询文档详情", BusinessType.Query, Action = "查询", Target = "文档")]
    public async Task<R<DocumentVo?>> Get(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentQuery(id), ct));

    [HttpGet("policy")]
    [RequirePermission("document:list")]
    [OperLog("查询文档策略", BusinessType.Query, Action = "查询", Target = "文档")]
    public async Task<R<DocumentPolicyVo>> Policy(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentPolicyQuery(), ct));

    [HttpPost("upload")]
    [RequirePermission("document:document:upload")]
    [OperLog("上传文档", BusinessType.Insert, Action = "上传", Target = "文档")]
    public async Task<R<long>> Upload(IFormFile file, [FromForm] long categoryId,
        [FromForm] List<long>? tagIds, [FromForm] string? name, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new SharedKernel.Exceptions.ServiceException("上传文件不能为空");
        }
        await using var stream = file.OpenReadStream();
        return R.Ok(await mediator.Send(new UploadDocumentCommand(file.FileName, name, file.ContentType,
            file.Length, stream, categoryId, tagIds ?? []), ct));
    }

    [HttpPost("generate")]
    [RequirePermission("document:document:upload")]
    [OperLog("生成文档", BusinessType.Insert, Action = "生成", Target = "文档")]
    public async Task<R<long>> Generate([FromBody] DocumentGenerateBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new GenerateDocumentCommand(body), ct));

    [HttpPut("{id:long}")]
    [RequirePermission("document:document:edit")]
    [OperLog("编辑文档", BusinessType.Update, Action = "编辑", Target = "文档")]
    public async Task<R<long>> Update(long id, [FromBody] DocumentUpdateBo body, CancellationToken ct)
    {
        body.Id = id;
        return R.Ok(await mediator.Send(new UpdateDocumentCommand(body), ct));
    }

    [HttpPost("{id:long}/publish")]
    [RequirePermission("document:document:publish")]
    [OperLog("发布文档", BusinessType.Update, Action = "发布", Target = "文档")]
    public async Task<R<long>> Publish(long id, [FromQuery] int version, CancellationToken ct)
        => R.Ok(await mediator.Send(new PublishDocumentCommand(id, version), ct));

    [HttpPost("{id:long}/archive")]
    [RequirePermission("document:document:archive")]
    [OperLog("归档文档", BusinessType.Update, Action = "归档", Target = "文档")]
    public async Task<R<long>> Archive(long id, [FromQuery] int version, CancellationToken ct)
        => R.Ok(await mediator.Send(new ArchiveDocumentCommand(id, version), ct));

    [HttpDelete("{ids}")]
    [RequirePermission("document:document:remove")]
    [OperLog("删除文档", BusinessType.Delete, Action = "删除", Target = "文档", TargetRouteKey = "ids")]
    public async Task<R<int>> Delete(string ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteDocumentsCommand(new DocumentBatchBo
        {
            Ids = IdListUtils.ParseLongIds(ids)
        }), ct));

    [HttpPost("batch/move")]
    [RequirePermission("document:document:edit")]
    [OperLog("批量移动文档", BusinessType.Update, Action = "移动", Target = "文档")]
    public async Task<R<int>> Move([FromBody] DocumentBatchMoveBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new MoveDocumentsCommand(body), ct));

    [HttpGet("{id:long}/preview")]
    [RequirePermission("document:document:preview")]
    [OperLog("预览文档", BusinessType.Query, Action = "预览", Target = "文档", IsSaveResponseData = false)]
    public Task<FileResult> Preview(long id, CancellationToken ct)
        => ReadContentAsync(id, false, false, ct);

    [HttpGet("{id:long}/download")]
    [RequirePermission("document:document:download")]
    [OperLog("下载文档", BusinessType.Export, Action = "下载", Target = "文档", IsSaveResponseData = false)]
    public Task<FileResult> Download(long id, CancellationToken ct)
        => ReadContentAsync(id, true, false, ct);

    [HttpPost("batch/download")]
    [RequirePermission("document:document:download")]
    [OperLog("批量下载文档", BusinessType.Export, Action = "下载", Target = "文档", IsSaveResponseData = false)]
    public async Task<FileResult> BatchDownload([FromBody] DocumentBatchBo body, CancellationToken ct)
    {
        var files = await mediator.Send(new ReadDocumentBatchCommand(body.Ids, RemoteIp(), UserAgent()), ct);
        try
        {
            using var output = new MemoryStream();
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                var index = 0;
                foreach (var file in files)
                {
                    var content = file.Content ?? throw new SharedKernel.Exceptions.ServiceException("文件内容不存在");
                    await using (content)
                    {
                        var name = Path.GetFileName(file.FileName);
                        var entry = archive.CreateEntry($"{++index:00}-{name}", CompressionLevel.Optimal);
                        await using var entryStream = entry.Open();
                        await content.CopyToAsync(entryStream, ct);
                    }
                }
            }
            return File(output.ToArray(), "application/zip", "documents.zip");
        }
        finally
        {
            foreach (var file in files)
            {
                file.Content?.Dispose();
            }
        }
    }

    [HttpGet("category/tree")]
    // 分类树同时是业务端列表筛选与上传选择的只读基础数据：只有文档查看权限的业务角色也应能读，
    // 分类管理权限（管理端分类维护页）保留放行，二者任一即可。
    [RequirePermission("document:list", "document:category:list")]
    [OperLog("查询文档分类树", BusinessType.Query, Action = "查询", Target = "文档分类")]
    public async Task<R<IReadOnlyList<DocumentCategoryVo>>> CategoryTree(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetCategoryTreeQuery(), ct));

    [HttpPost("category")]
    [RequirePermission("document:category:add")]
    [OperLog("新增文档分类", BusinessType.Insert, Action = "新增", Target = "文档分类")]
    public async Task<R<long>> AddCategory([FromBody] DocumentCategoryBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateDocumentCategoryCommand(body), ct));

    [HttpPut("category/{id:long}")]
    [RequirePermission("document:category:edit")]
    [OperLog("修改文档分类", BusinessType.Update, Action = "修改", Target = "文档分类")]
    public async Task<R<long>> UpdateCategory(long id, [FromBody] DocumentCategoryBo body, CancellationToken ct)
    {
        body.Id = id;
        return R.Ok(await mediator.Send(new UpdateDocumentCategoryCommand(body), ct));
    }

    [HttpDelete("category/{id:long}")]
    [RequirePermission("document:category:remove")]
    [OperLog("删除文档分类", BusinessType.Delete, Action = "删除", Target = "文档分类")]
    public async Task<R<bool>> DeleteCategory(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteDocumentCategoryCommand(id), ct));

    /// <summary>下载文档分类树导入模板（GET /document/category/import/template）</summary>
    [HttpGet("category/import/template")]
    [RequirePermission("document:category:add")]
    [OperLog("导出文档分类导入模板", BusinessType.Export, Action = "导出", Target = "文档分类",
        IsSaveResponseData = false)]
    public async Task<FileContentResult> ImportTemplate(CancellationToken ct)
    {
        var content = await excelExporter.ExportSheetsAsync(
            [("填写说明", CategoryInstructionHeaders, CategoryTemplateInstructions),
             ("分类数据", CategoryImportHeaders, Array.Empty<IReadOnlyList<object?>>())],
            "文档分类导入模板", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("文档分类导入模板"));
        return File(file.Content, global::MudAdmin.Api.Contracts.Documents.Excel.ExcelFile.ContentType,
            file.FileName);
    }

    /// <summary>导出当前分类树为导入底稿（GET /document/category/import/tree-template；可直接改后回传）</summary>
    [HttpGet("category/import/tree-template")]
    [RequirePermission("document:category:add")]
    [OperLog("导出文档分类树底稿", BusinessType.Export, Action = "导出", Target = "文档分类",
        IsSaveResponseData = false)]
    public async Task<FileContentResult> TreeTemplate(CancellationToken ct)
    {
        var tree = await mediator.Send(new GetCategoryTreeQuery(), ct);
        var rows = new List<IReadOnlyList<object?>>();
        foreach (var root in tree)
        {
            AppendCategoryRows(root, [], rows);
        }

        var content = await excelExporter.ExportSheetsAsync(
            [("填写说明", CategoryInstructionHeaders, CategoryTemplateInstructions),
             ("分类数据", CategoryImportHeaders, rows)],
            "文档分类树底稿", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("文档分类树底稿"));
        return File(file.Content, global::MudAdmin.Api.Contracts.Documents.Excel.ExcelFile.ContentType,
            file.FileName);
    }

    private static void AppendCategoryRows(DocumentCategoryVo node, IReadOnlyList<string> parentPath,
        List<IReadOnlyList<object?>> rows)
    {
        var path = parentPath.Append(node.Name).ToList();
        rows.Add([string.Join(TreeImportParser.Separator, path), node.Code, node.Sort, node.Color, node.Icon,
            node.Description]);

        foreach (var child in node.Children)
        {
            AppendCategoryRows(child, path, rows);
        }
    }

    /// <summary>解析文档分类导入文件（POST /document/category/import/parse；只预览不落库）</summary>
    [HttpPost("category/import/parse")]
    [RequirePermission("document:category:add")]
    [OperLog("解析文档分类导入文件", BusinessType.Import, Action = "解析", Target = "文档分类")]
    public async Task<R<TreeImportPreviewVo>> Parse(IFormFile? file, CancellationToken ct)
    {
        var content = await ReadImportFileAsync(file, ct);
        return R.Ok(await mediator.Send(new PreviewDocumentCategoryImportCommand(content), ct));
    }

    /// <summary>解析文本粘贴的分类路径（POST /document/category/import/parse-text）</summary>
    [HttpPost("category/import/parse-text")]
    [RequirePermission("document:category:add")]
    [OperLog("解析文档分类路径文本", BusinessType.Import, Action = "解析", Target = "文档分类")]
    public async Task<R<TreeImportPreviewVo>> ParseText([FromBody] TreeImportTextBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new PreviewDocumentCategoryImportTextCommand(body.Text), ct));

    /// <summary>导入文档分类树（POST /document/category/import；整批事务，任一行不合法则全部回滚）</summary>
    [HttpPost("category/import")]
    [RequirePermission("document:category:add")]
    [RepeatSubmit]
    [OperLog("批量导入文档分类", BusinessType.Import, Action = "导入", Target = "文档分类")]
    public async Task<R<TreeImportResultVo>> Import(IFormFile? file, CancellationToken ct)
    {
        var content = await ReadImportFileAsync(file, ct);
        return R.Ok(await mediator.Send(new ImportDocumentCategoryTreeCommand(content), ct));
    }

    /// <summary>导入文本粘贴的分类路径（POST /document/category/import/text）</summary>
    [HttpPost("category/import/text")]
    [RequirePermission("document:category:add")]
    [RepeatSubmit]
    [OperLog("批量导入文档分类文本", BusinessType.Import, Action = "导入", Target = "文档分类")]
    public async Task<R<TreeImportResultVo>> ImportText([FromBody] TreeImportTextBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new ImportDocumentCategoryTreeTextCommand(body.Text), ct));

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

    [HttpGet("tag")]
    [RequirePermission("document:tag:list")]
    [OperLog("查询文档标签", BusinessType.Query, Action = "查询", Target = "文档标签")]
    public async Task<R<PageResult<DocumentTagVo>>> Tags([FromQuery] PageQuery page,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetTagPageQuery(page, keyword), ct));

    [HttpPost("tag")]
    [RequirePermission("document:tag:add")]
    [OperLog("新增文档标签", BusinessType.Insert, Action = "新增", Target = "文档标签")]
    public async Task<R<long>> AddTag([FromBody] DocumentTagBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateDocumentTagCommand(body), ct));

    [HttpPut("tag/{id:long}")]
    [RequirePermission("document:tag:edit")]
    [OperLog("修改文档标签", BusinessType.Update, Action = "修改", Target = "文档标签")]
    public async Task<R<long>> UpdateTag(long id, [FromBody] DocumentTagBo body, CancellationToken ct)
    {
        body.Id = id;
        return R.Ok(await mediator.Send(new UpdateDocumentTagCommand(body), ct));
    }

    [HttpDelete("tag/{id:long}")]
    [RequirePermission("document:tag:remove")]
    [OperLog("删除文档标签", BusinessType.Delete, Action = "删除", Target = "文档标签")]
    public async Task<R<bool>> DeleteTag(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteDocumentTagCommand(id), ct));

    [HttpGet("recycle/list")]
    [RequirePermission("document:recycle:list")]
    [OperLog("查询回收站", BusinessType.Query, Action = "查询", Target = "回收站")]
    public async Task<R<PageResult<DocumentVo>>> Recycle([FromQuery] DocumentPageQuery query, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetRecyclePageQuery(query), ct));

    [HttpGet("recycle/policy")]
    [RequirePermission("document:recycle:list")]
    [OperLog("查询回收站策略", BusinessType.Query, Action = "查询", Target = "回收站")]
    public async Task<R<DocumentRecyclePolicyVo>> RecyclePolicy(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentRecyclePolicyQuery(), ct));

    [HttpPost("recycle/restore")]
    [RequirePermission("document:recycle:restore")]
    [OperLog("恢复文档", BusinessType.Update, Action = "恢复", Target = "回收站")]
    public async Task<R<int>> Restore([FromBody] DocumentBatchBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new RestoreDocumentsCommand(body), ct));

    [HttpDelete("recycle/purge")]
    [RequirePermission("document:recycle:purge")]
    [OperLog("彻底删除文档", BusinessType.Delete, Action = "彻底删除", Target = "回收站")]
    public async Task<R<int>> Purge([FromBody] DocumentBatchBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new PurgeDocumentsCommand(body), ct));

    [HttpPost("recycle/clear")]
    [RequirePermission("document:recycle:purge")]
    [OperLog("清空回收站", BusinessType.Delete, Action = "清空回收站", Target = "回收站")]
    public async Task<R<int>> ClearRecycle(CancellationToken ct)
        => R.Ok(await mediator.Send(new ClearRecycleBinCommand(), ct));

    [HttpGet("recycle/{id:long}/preview")]
    [RequirePermission("document:recycle:list", "document:document:preview", Mode = PermissionMode.All)]
    [OperLog("预览回收站文档", BusinessType.Query, Action = "预览", Target = "回收站", IsSaveResponseData = false)]
    public Task<FileResult> RecyclePreview(long id, CancellationToken ct)
        => ReadContentAsync(id, false, true, ct);

    [HttpGet("recycle/{id:long}/download")]
    [RequirePermission("document:recycle:list", "document:document:download", Mode = PermissionMode.All)]
    [OperLog("下载回收站文档", BusinessType.Export, Action = "下载", Target = "回收站", IsSaveResponseData = false)]
    public Task<FileResult> RecycleDownload(long id, CancellationToken ct)
        => ReadContentAsync(id, true, true, ct);

    [HttpGet("permission/list")]
    [RequirePermission("document:permission:list")]
    [OperLog("查询文档授权", BusinessType.Query, Action = "查询", Target = "文档授权")]
    public async Task<R<PageResult<DocumentVo>>> PermissionList([FromQuery] DocumentPageQuery query,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetPermissionPageQuery(query), ct));

    [HttpGet("{id:long}/grants")]
    [RequirePermission("document:permission:set")]
    [OperLog("查询文档授权", BusinessType.Query, Action = "查询", Target = "文档授权")]
    public async Task<R<ResourceGrantConfigVo>> Grants(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentGrantsQuery(id), ct));

    [HttpPut("{id:long}/grants")]
    [RequirePermission("document:permission:set")]
    [OperLog("设置文档授权", BusinessType.Update, Action = "授权", Target = "文档授权")]
    public async Task<R<int>> SaveGrants(long id, [FromBody] SaveResourceGrantsBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new SaveDocumentGrantsCommand(id, body), ct));

    [HttpGet("share/list")]
    [RequirePermission("document:share:list")]
    [OperLog("查询文档分享", BusinessType.Query, Action = "查询", Target = "文档分享")]
    public async Task<R<PageResult<DocumentShareVo>>> Shares([FromQuery] DocumentSharePageQuery query,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSharePageQuery(query), ct));

    [HttpPost("share")]
    [RequirePermission("document:document:share")]
    [OperLog("创建文档分享", BusinessType.Insert, Action = "分享", Target = "文档分享")]
    public async Task<R<DocumentShareCreatedVo>> CreateShare([FromBody] CreateDocumentShareBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateDocumentShareCommand(body), ct));

    [HttpPut("share/{id:long}/cancel")]
    [RequirePermission("document:share:cancel")]
    [OperLog("取消文档分享", BusinessType.Update, Action = "取消", Target = "文档分享")]
    public async Task<R<bool>> CancelShare(long id, [FromQuery] int version, CancellationToken ct)
        => R.Ok(await mediator.Send(new CancelDocumentShareCommand(id, version), ct));

    [HttpDelete("share/{id:long}")]
    [RequirePermission("document:share:remove")]
    [OperLog("删除文档分享", BusinessType.Delete, Action = "删除", Target = "文档分享")]
    public async Task<R<bool>> DeleteShare(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteDocumentShareCommand(id), ct));

    /// <summary>
    /// 批量导入文档到知识库（文档中心与知识库两侧共用的唯一写入口）：
    /// 返回已提交与已跳过的文档 id，目标是"接口返回即口径"，不依赖异步消费结果。
    /// </summary>
    [HttpPost("batch/knowledge-import")]
    [RequirePermission("document:document:edit")]
    [OperLog("批量导入文档到知识库", BusinessType.Import, Action = "导入", Target = "文档")]
    public async Task<R<DocumentBatchKnowledgeImportVo>> BatchImportKnowledge(
        [FromBody] DocumentBatchKnowledgeImportBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new ImportDocumentsToKnowledgeCommand(body), ct));

    [HttpGet("report/overview")]
    [RequirePermission("document:report:view")]
    [OperLog("查询文档概览报表", BusinessType.Query, Action = "查询", Target = "文档报表")]
    public async Task<R<DocumentOverviewVo>> Overview([FromQuery] DocumentReportQuery range, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentOverviewQuery(range), ct));

    [HttpGet("report/by-type")]
    [RequirePermission("document:report:view")]
    [OperLog("查询文档类型报表", BusinessType.Query, Action = "查询", Target = "文档报表")]
    public async Task<R<IReadOnlyList<DocumentTypeReportItemVo>>> ByType([FromQuery] DocumentReportQuery range,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentByTypeQuery(range), ct));

    [HttpGet("report/by-category")]
    [RequirePermission("document:report:view")]
    [OperLog("查询文档分类报表", BusinessType.Query, Action = "查询", Target = "文档报表")]
    public async Task<R<IReadOnlyList<DocumentCategoryReportItemVo>>> ByCategory(
        [FromQuery] DocumentReportQuery range, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentByCategoryQuery(range), ct));

    [HttpGet("report/trend")]
    [RequirePermission("document:report:view")]
    [OperLog("查询文档访问趋势", BusinessType.Query, Action = "查询", Target = "文档报表")]
    public async Task<R<IReadOnlyList<DocumentTrendPointVo>>> Trend([FromQuery] DocumentReportQuery range,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentTrendQuery(range), ct));

    [HttpGet("report/by-type/export")]
    [RequirePermission("document:report:view")]
    [OperLog("导出文档类型报表", BusinessType.Export, Action = "导出", Target = "文档报表")]
    public async Task<FileResult> ExportByType([FromQuery] DocumentReportQuery range, CancellationToken ct)
    {
        var data = await mediator.Send(new GetDocumentByTypeQuery(range), ct);
        var rows = data.Select(a => new List<object?>
        {
            a.FileSuffix, a.DocumentCount, a.TotalSize
        }).ToList();
        var bytes = await excelExporter.ExportDynamicAsync(["文件类型", "文档数量", "总大小(字节)"], rows,
            "文档类型统计", ct);
        return ExcelFile(bytes, "文档类型统计");
    }

    [HttpGet("report/by-category/export")]
    [RequirePermission("document:report:view")]
    [OperLog("导出文档分类报表", BusinessType.Export, Action = "导出", Target = "文档报表")]
    public async Task<FileResult> ExportByCategory([FromQuery] DocumentReportQuery range, CancellationToken ct)
    {
        var data = await mediator.Send(new GetDocumentByCategoryQuery(range), ct);
        var rows = data.Select(a => new List<object?>
        {
            a.CategoryName, a.DocumentCount, a.TotalSize
        }).ToList();
        var bytes = await excelExporter.ExportDynamicAsync(["分类", "文档数量", "总大小(字节)"], rows,
            "文档分类统计", ct);
        return ExcelFile(bytes, "文档分类统计");
    }

    [HttpGet("access-log/list")]
    [RequirePermission("document:access-log:list")]
    [OperLog("查询文档访问日志", BusinessType.Query, Action = "查询", Target = "文档访问日志")]
    public async Task<R<PageResult<DocumentAccessLogVo>>> AccessLogs([FromQuery] DocumentAccessLogQuery query,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetDocumentAccessLogPageQuery(query), ct));

    [HttpGet("access-log/export")]
    [RequirePermission("document:access-log:list")]
    [OperLog("导出文档访问日志", BusinessType.Export, Action = "导出", Target = "文档访问日志")]
    public async Task<FileResult> ExportAccessLogs([FromQuery] DocumentAccessLogQuery query, CancellationToken ct)
    {
        query.PageNum = 1;
        query.PageSize = 10000;
        var data = await mediator.Send(new GetDocumentAccessLogPageQuery(query), ct);
        var actionLabels = await dictService.GetAllDictAsync("document_access_action", ct);
        var rows = data.Rows.Select(a => new List<object?>
        {
            a.CreateTime, a.DocumentName, a.FileSuffix,
            actionLabels.GetValueOrDefault(a.Action, a.Action),
            a.UserId, a.UserName, a.Ip, a.UserAgent
        }).ToList();
        var bytes = await excelExporter.ExportDynamicAsync(
            ["访问时间", "文档", "类型", "动作", "操作人ID", "操作人", "IP", "User-Agent"], rows,
            "文档访问日志", ct);
        return ExcelFile(bytes, "文档访问日志");
    }

    [HttpPost("share/{id:long}/renew")]
    [RequirePermission("document:share:renew")]
    [OperLog("续期文档分享", BusinessType.Update, Action = "续期", Target = "文档分享")]
    public async Task<R<DocumentShareCreatedVo>> RenewShare(long id, [FromBody] DocumentShareRenewBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new RenewDocumentShareCommand(id, body), ct));

    [HttpPost("{id:long}/favorite")]
    [RequirePermission("document:list")]
    [OperLog("收藏文档", BusinessType.Insert, Action = "收藏", Target = "文档")]
    public async Task<R<bool>> AddFavorite(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddDocumentFavoriteCommand(id), ct));

    [HttpDelete("{id:long}/favorite")]
    [RequirePermission("document:list")]
    [OperLog("取消收藏文档", BusinessType.Delete, Action = "取消收藏", Target = "文档")]
    public async Task<R<bool>> RemoveFavorite(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new RemoveDocumentFavoriteCommand(id), ct));

    private FileContentResult ExcelFile(byte[] bytes, string baseName)
        => File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"{exportNaming.Timestamped(baseName)}.xlsx");

    private async Task<FileResult> ReadContentAsync(long id, bool download, bool includeDeleted,
        CancellationToken ct)
    {
        var result = await mediator.Send(new ReadDocumentContentCommand(id, download, RemoteIp(), UserAgent(),
            includeDeleted), ct) ?? throw new ServiceException("文件不存在");
        var file = result.File;
        var content = file.Content ?? throw new ServiceException("文件内容不存在");
        await using (content)
        {
            if (download)
            {
                return File(await ReadAllAsync(content, ct), file.ContentType, file.FileName);
            }
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(await ReadAllAsync(content, ct), file.ContentType);
        }
    }

    private string? RemoteIp() => contextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    private string? UserAgent()
    {
        var value = contextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}
