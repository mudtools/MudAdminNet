using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Demo.Dtos;

namespace MudAdmin.Modules.Demo.Application;


/// <summary>分页查询（对应源 GET /demo/testDemo/list；入参 TestDemoQuery 的 key/value 条件）</summary>
public sealed record GetTestDemoPageQuery(PageQuery Page, string? TestKey, string? Value, string? Keyword)
    : IQuery<PageResult<TestDemoVo>>;

/// <summary>
/// 导出查询（POST /demo/testDemo/export 与 /exportPdf）：筛选与数据权限口径同列表，不分页。
/// </summary>
public sealed record GetTestDemoExportQuery(string? TestKey, string? Value, string? Keyword)
    : IQuery<IReadOnlyList<TestDemoExportVo>>;

/// <summary>单条详情（对应源 GET /demo/testDemo/{id}）</summary>
public sealed record GetTestDemoQuery(long Id) : IQuery<TestDemoVo?>;
