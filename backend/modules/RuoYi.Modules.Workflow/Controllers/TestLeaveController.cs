using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RuoYi.Api.Contracts.Documents;
using RuoYi.Api.Contracts.Documents.Excel;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Dtos;

using RuoYi.SharedKernel.Log;

namespace RuoYi.Modules.Workflow.Controllers;

/// <summary>
/// 请假示例控制器（对应源 TestLeaveController，/workflow/leave 路由 1:1）：
/// 演示业务单据与流程引擎联动——新增/修改/提交发起（submitAndFlowStart）后由流程回调回写单据状态。
/// </summary>
[ApiController]
[OperLog("请假")]
[Route("workflow/leave")]
[Authorize]
public sealed class TestLeaveController(
    IMediator mediator,
    IExcelExporter excelExporter,
    IExportNaming exportNaming) : ControllerBase
{
    /// <summary>分页查询请假列表（GET /workflow/leave/list）</summary>
    [HttpGet("list")]
    [RequirePermission("workflow:leave:list")]
    public async Task<R<PageResult<TestLeaveVo>>> List([FromQuery] TestLeaveBo leave, [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetTestLeavePageQuery(page, leave), ct));

    /// <summary>导出请假列表（POST /workflow/leave/export）</summary>
    [HttpPost("export")]
    [RequirePermission("workflow:leave:export")]
    [OperLog("请假", BusinessType.Export, Action = "导出请假", IsSaveResponseData = false)]
    public async Task<FileContentResult> Export([FromQuery] TestLeaveBo leave, CancellationToken ct)
    {
        var rows = await mediator.Send(new GetTestLeaveListQuery(leave), ct);
        var content = await excelExporter.ExportAsync(rows, "请假", ct);
        var file = new ExcelFile(content, exportNaming.Timestamped("请假"));
        return File(file.Content, ExcelFile.ContentType, file.FileName);
    }

    /// <summary>获取请假单详情（GET /workflow/leave/{id}；已发起时回填流程编码）</summary>
    [HttpGet("{id:long}")]
    [RequirePermission("workflow:leave:query")]
    public async Task<R<TestLeaveVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetTestLeaveQuery(id), ct));

    /// <summary>新增请假单（POST /workflow/leave）</summary>
    [HttpPost]
    [RepeatSubmit]
    [RequirePermission("workflow:leave:add")]
    [OperLog("请假", BusinessType.Insert, Action = "新增请假", Target = "请假单")]
    public async Task<R<TestLeaveVo>> Add([FromBody] TestLeaveBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddTestLeaveCommand(body), ct));

    /// <summary>提交请假单并同步发起流程（POST /workflow/leave/submitAndFlowStart）</summary>
    [HttpPost("submitAndFlowStart")]
    [RepeatSubmit]
    [RequirePermission("workflow:leave:add")]
    [OperLog("请假", BusinessType.Insert, Action = "提交并启动流程", Target = "请假单")]
    public async Task<R<TestLeaveVo>> SubmitAndFlowStart([FromBody] TestLeaveBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new SubmitTestLeaveCommand(body), ct));

    /// <summary>修改请假单（PUT /workflow/leave）</summary>
    [HttpPut]
    [RepeatSubmit]
    [RequirePermission("workflow:leave:edit")]
    [OperLog("请假", BusinessType.Update, Action = "修改请假", Target = "请假单")]
    public async Task<R<TestLeaveVo>> Edit([FromBody] TestLeaveBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateTestLeaveCommand(body), ct));

    /// <summary>批量删除请假单（DELETE /workflow/leave/{ids}；物理删除并级联清理流程实例）</summary>
    [HttpDelete("{ids}")]
    [RequirePermission("workflow:leave:remove")]
    [OperLog("请假", BusinessType.Delete, Action = "删除请假", Target = "请假单", TargetRouteKey = "ids")]
    public async Task<R<bool>> Remove([FromRoute] string ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteTestLeaveCommand(ParseIds(ids)), ct));

    /// <summary>逗号分隔 id 串解析（源 @PathVariable Long[] 的等价绑定）</summary>
    private static long[] ParseIds(string ids)
        => ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
}
