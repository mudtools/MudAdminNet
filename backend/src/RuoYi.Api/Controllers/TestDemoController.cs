using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Application.Demo;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Controllers;

/// <summary>
/// 测试单表控制器（对应源 TestDemoController；WP0.2 冒烟验证载体）：
/// 分页契约（total/rows）、逻辑删除、数据权限过滤、自动填充、大数转字符串、翻译/脱敏。
/// </summary>
[ApiController]
[Route("demo/testDemo")]
[Authorize]
public sealed class TestDemoController(IMediator mediator) : ControllerBase
{
    /// <summary>分页列表（GET /demo/testDemo/list?pageNum=1&amp;pageSize=10&amp;testKey=...）</summary>
    [HttpGet("list")]
    public async Task<PageResult<TestDemoVo>> List([FromQuery] PageQuery page, [FromQuery] string? testKey,
        [FromQuery] string? value, CancellationToken ct)
        => await mediator.Send(new GetTestDemoPageQuery(page, testKey, value), ct);

    /// <summary>详情（GET /demo/testDemo/{id}）</summary>
    [HttpGet("{id:long}")]
    public async Task<TestDemoVo?> Get(long id, CancellationToken ct)
        => await mediator.Send(new GetTestDemoQuery(id), ct);

    /// <summary>新增（POST /demo/testDemo）</summary>
    [HttpPost]
    public async Task<long> Add([FromBody] TestDemoBo body, CancellationToken ct)
        => await mediator.Send(new AddTestDemoCommand(body), ct);

    /// <summary>修改（PUT /demo/testDemo）</summary>
    [HttpPut]
    public async Task<long?> Update([FromBody] TestDemoBo body, CancellationToken ct)
        => await mediator.Send(new UpdateTestDemoCommand(body), ct);

    /// <summary>删除（DELETE /demo/testDemo/{ids}；逻辑删除）</summary>
    [HttpDelete("{ids}")]
    public async Task<int> Delete([FromRoute] string ids, CancellationToken ct)
    {
        var parsed = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(a => long.TryParse(a, out _))
            .Select(long.Parse)
            .ToArray();
        return await mediator.Send(new DeleteTestDemoCommand(parsed), ct);
    }
}
