using FreeSql;
using Mediator;
using RuoYi.Application.DataPermission;
using RuoYi.Domain.Demo;
using RuoYi.Domain.Shared;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Application.Demo;

/// <summary>分页查询（对应源 GET /demo/testDemo/list；入参 TestDemoQuery 的 key/value 条件）</summary>
public sealed record GetTestDemoPageQuery(PageQuery Page, string? TestKey, string? Value)
    : IQuery<PageResult<TestDemoVo>>;

/// <summary>单条详情（对应源 GET /demo/testDemo/{id}）</summary>
public sealed record GetTestDemoQuery(long Id) : IQuery<TestDemoVo?>;

/// <summary>
/// 分页查询 Handler —— 数据权限 + 分页契约（PageResult: total/rows）+ 逻辑删除（全局过滤器自动生效）。
/// </summary>
public sealed class GetTestDemoPageQueryHandler(IFreeSql fsql, IDataScopeService dataScope)
    : IQueryHandler<GetTestDemoPageQuery, PageResult<TestDemoVo>>
{
    public async ValueTask<PageResult<TestDemoVo>> Handle(GetTestDemoPageQuery query, CancellationToken ct)
    {
        var select = fsql.Select<TestDemo>()
            .WhereIf(!string.IsNullOrEmpty(query.TestKey), a => a.TestKey == query.TestKey)
            .WhereIf(!string.IsNullOrEmpty(query.Value), a => a.Value == query.Value)
            // 数据权限：按 dept_id/user_id 过滤（权限码 demo:testDemo:list；与源端 @DataPermission 一致）
            .ApplyDataPermission(a => a.DeptId, a => a.UserId, "demo:testDemo:list", dataScope);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(ct);

        foreach (var order in pageRequest.OrderBy ?? [])
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }
        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new TestDemoVo
            {
                Id = a.Id,
                DeptId = a.DeptId,
                UserId = a.UserId,
                OrderNum = a.OrderNum,
                TestKey = a.TestKey,
                Value = a.Value,
                Remark = a.Remark,
                Version = a.Version,
                CreateTime = a.CreateTime
            }, ct);

        return PageResult<TestDemoVo>.Build(rows, total);
    }
}

/// <summary>单条详情 Handler（逻辑删除行由全局过滤器排除）</summary>
public sealed class GetTestDemoQueryHandler(IFreeSql fsql) : IQueryHandler<GetTestDemoQuery, TestDemoVo?>
{
    public async ValueTask<TestDemoVo?> Handle(GetTestDemoQuery query, CancellationToken ct)
    {
        var entity = await fsql.Select<TestDemo>().Where(a => a.Id == query.Id).FirstAsync(ct);
        if (entity is null)
        {
            return null;
        }
        return new TestDemoVo
        {
            Id = entity.Id,
            DeptId = entity.DeptId,
            UserId = entity.UserId,
            OrderNum = entity.OrderNum,
            TestKey = entity.TestKey,
            Value = entity.Value,
            Remark = entity.Remark,
            Version = entity.Version,
            CreateTime = entity.CreateTime
        };
    }
}