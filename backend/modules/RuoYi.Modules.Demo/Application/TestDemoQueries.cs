using RuoYi.Api.Contracts.Querying;
using RuoYi.Modules.Demo.Dtos;

namespace RuoYi.Modules.Demo.Application;


/// <summary>分页查询（对应源 GET /demo/testDemo/list；入参 TestDemoQuery 的 key/value 条件）</summary>
public sealed record GetTestDemoPageQuery(PageQuery Page, string? TestKey, string? Value, string? Keyword)
    : IQuery<PageResult<TestDemoVo>>;

/// <summary>单条详情（对应源 GET /demo/testDemo/{id}）</summary>
public sealed record GetTestDemoQuery(long Id) : IQuery<TestDemoVo?>;
