using Mediator;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Querying;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Application.Demo;

// 读侧说明（方案 B）：此处只定义用例意图（Query），实现位于
// Infrastructure/ReadModels/Demo/TestDemoQueryHandlers.cs —— 允许 FreeSql ISelect→DTO 直出，
// 但 ORM 类型不得出现在应用层。

/// <summary>分页查询（对应源 GET /demo/testDemo/list；入参 TestDemoQuery 的 key/value 条件）</summary>
public sealed record GetTestDemoPageQuery(PageQuery Page, string? TestKey, string? Value)
    : IQuery<PageResult<TestDemoVo>>;

/// <summary>单条详情（对应源 GET /demo/testDemo/{id}）</summary>
public sealed record GetTestDemoQuery(long Id) : IQuery<TestDemoVo?>;
