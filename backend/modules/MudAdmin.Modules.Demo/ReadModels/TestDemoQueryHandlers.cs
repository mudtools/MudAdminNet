using FreeSql;
using Mediator;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Demo.Dtos;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Demo.Application;
using MudAdmin.Modules.Demo.Domain;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Demo.ReadModels;

// 读侧（方案 B）：查询实现位于模块读模型层，允许 ISelect→DTO 直出，不强制聚合根；
// 应用层只保留 Query 定义，因此 ORM 类型不会污染 Application。

/// <summary>
/// 分页查询 Handler —— 数据权限 + 分页契约（PageResult: total/rows）+ 逻辑删除（全局过滤器自动生效）。
/// </summary>
public sealed class GetTestDemoPageQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetTestDemoPageQuery, PageResult<TestDemoVo>>
{
    public async ValueTask<PageResult<TestDemoVo>> Handle(GetTestDemoPageQuery query, CancellationToken ct)
    {
        var select = fsql.Select<TestDemo>()
            .WhereIf(!string.IsNullOrEmpty(query.TestKey), a => a.TestKey == query.TestKey)
            .WhereIf(!string.IsNullOrEmpty(query.Value), a => a.Value == query.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.TestKey.Contains(query.Keyword!) ||
                a.Value.Contains(query.Keyword!) ||
                a.Remark!.Contains(query.Keyword!));

        // 数据权限：按 dept_id/user_id 过滤（权限码 demo:testDemo:list；与源端 @DataPermission 一致）
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.UserId, "demo:testDemo:list", ct);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(ct);

        // 排序字段按实体元数据白名单校验（防非法列名/拼写错误）
        foreach (var order in OrderByMapper.Map<TestDemo>(pageRequest))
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

        return PageResult.Build(rows, total);
    }
}

/// <summary>
/// 导出 Handler —— 数据权限与筛选口径同列表，不分页；
/// 行数上限由导出器的配额限制统一拦截。
/// </summary>
public sealed class GetTestDemoExportQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetTestDemoExportQuery, IReadOnlyList<TestDemoExportVo>>
{
    public async ValueTask<IReadOnlyList<TestDemoExportVo>> Handle(GetTestDemoExportQuery query,
        CancellationToken ct)
    {
        var select = fsql.Select<TestDemo>()
            .WhereIf(!string.IsNullOrEmpty(query.TestKey), a => a.TestKey == query.TestKey)
            .WhereIf(!string.IsNullOrEmpty(query.Value), a => a.Value == query.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.TestKey.Contains(query.Keyword!) ||
                a.Value.Contains(query.Keyword!) ||
                a.Remark!.Contains(query.Keyword!));

        // 数据权限与列表一致（权限码 demo:testDemo:list）
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.UserId, "demo:testDemo:list", ct);

        var rows = await select
            .OrderByDescending(a => a.Id)
            .ToListAsync(a => new TestDemoExportVo
            {
                Id = a.Id,
                TestKey = a.TestKey,
                Value = a.Value,
                OrderNum = a.OrderNum,
                DeptId = a.DeptId,
                UserId = a.UserId,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, ct);

        return rows;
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
