using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Documents.Pdf;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Demo.Application;
using MudAdmin.Modules.Demo.Dtos;

namespace MudAdmin.Modules.Demo.Controllers;

/// <summary>
/// 测试单表控制器（对应源 TestDemoController；迁移验收载体）：
/// 分页契约（total/rows）、逻辑删除、数据权限过滤、自动填充、大数转字符串、翻译/脱敏。
/// 契约：显式返回 R&lt;T&gt;，OpenAPI 与实际响应体一致。
/// </summary>
[ApiController]
[Route("demo/testDemo")]
[Authorize]
public sealed class TestDemoController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IPdfExporter pdfExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页列表（GET /demo/testDemo/list?pageNum=1&amp;pageSize=10&amp;testKey=...）</summary>
    [HttpGet("list")]
    public async Task<R<PageResult<TestDemoVo>>> List([FromQuery] PageQuery page, [FromQuery] string? testKey,
        [FromQuery] string? value, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetTestDemoPageQuery(page, testKey, value, keyword), ct));

    /// <summary>导出 Excel（POST /demo/testDemo/export；筛选与数据权限同列表）</summary>
    [HttpPost("export")]
    public async Task<FileContentResult> Export([FromQuery] string? testKey, [FromQuery] string? value,
        [FromQuery] string? keyword, CancellationToken ct)
    {
        var rows = await mediator.Send(new GetTestDemoExportQuery(testKey, value, keyword), ct);
        var content = await excelExporter.ExportAsync(rows, "测试单表", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("测试单表"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>导出 PDF（POST /demo/testDemo/exportPdf；与 Excel 共用列映射与查询）</summary>
    [HttpPost("exportPdf")]
    public async Task<FileContentResult> ExportPdf([FromQuery] string? testKey, [FromQuery] string? value,
        [FromQuery] string? keyword, CancellationToken ct)
    {
        var rows = await mediator.Send(new GetTestDemoExportQuery(testKey, value, keyword), ct);
        var content = await pdfExporter.ExportAsync(rows, "测试单表", ct);
        var file = new PdfFile(content, exportNaming.Timestamped("测试单表"));
        return File(file.Content, PdfFile.ContentType, file.FileName);
    }

    /// <summary>详情（GET /demo/testDemo/{id}）</summary>
    [HttpGet("{id:long}")]
    public async Task<R<TestDemoVo?>> Get(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetTestDemoQuery(id), ct));

    /// <summary>新增（POST /demo/testDemo）</summary>
    [HttpPost]
    public async Task<R<long>> Add([FromBody] TestDemoBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddTestDemoCommand(body), ct));

    /// <summary>修改（PUT /demo/testDemo）</summary>
    [HttpPut]
    public async Task<R<long?>> Update([FromBody] TestDemoBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateTestDemoCommand(body), ct));

    /// <summary>删除（DELETE /demo/testDemo/{ids}；逻辑删除）</summary>
    [HttpDelete("{ids}")]
    public async Task<R<int>> Delete([FromRoute] string ids, CancellationToken ct)
    {
        var parsed = IdListUtils.ParseLongIds(ids);
        return R.Ok(await mediator.Send(new DeleteTestDemoCommand(parsed), ct));
    }
}
