using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Modules.Demo.Dtos;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Demo.Application;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Modules.Demo.Controllers;

/// <summary>
/// 测试单表控制器（对应源 TestDemoController；迁移验收载体）：
/// 分页契约（total/rows）、逻辑删除、数据权限过滤、自动填充、大数转字符串、翻译/脱敏。
/// 契约：显式返回 R&lt;T&gt;，OpenAPI 与实际响应体一致。
/// </summary>
[ApiController]
[Route("demo/testDemo")]
[Authorize]
public sealed class TestDemoController(IMediator mediator) : ControllerBase
{
    /// <summary>分页列表（GET /demo/testDemo/list?pageNum=1&amp;pageSize=10&amp;testKey=...）</summary>
    [HttpGet("list")]
    public async Task<R<PageResult<TestDemoVo>>> List([FromQuery] PageQuery page, [FromQuery] string? testKey,
        [FromQuery] string? value, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetTestDemoPageQuery(page, testKey, value), ct));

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
        var parsed = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
        return R.Ok(await mediator.Send(new DeleteTestDemoCommand(parsed), ct));
    }
}
