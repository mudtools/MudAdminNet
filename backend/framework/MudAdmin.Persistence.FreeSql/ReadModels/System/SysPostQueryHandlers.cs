using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 ISelect→DTO 直出；应用层只保留 Query 定义。

/// <summary>
/// 岗位分页 Handler（对应源 selectPagePostList）：
/// 编码/类别/名称模糊、状态等值、deptId 单部门、belongDeptId 部门树、创建时间区间；
/// 默认按 post_sort 升序（源 orderByAsc）+ 前端排序列叠加；数据权限 dept_id + create_by。
/// </summary>
public sealed class GetSysPostPageQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysPostPageQuery, PageResult<SysPostVo>>
{
    public async ValueTask<PageResult<SysPostVo>> Handle(GetSysPostPageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysPost>()
            .WhereIf(!string.IsNullOrEmpty(query.PostCode), a => a.PostCode.Contains(query.PostCode!))
            .WhereIf(!string.IsNullOrEmpty(query.PostCategory), a => a.PostCategory!.Contains(query.PostCategory!))
            .WhereIf(!string.IsNullOrEmpty(query.PostName), a => a.PostName.Contains(query.PostName!))
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.PostCode.Contains(query.Keyword!) ||
                a.PostName.Contains(query.Keyword!) ||
                a.PostCategory!.Contains(query.Keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime < query.EndTime);

        if (query.DeptId.HasValue)
        {
            select = select.Where(a => a.DeptId == query.DeptId.Value);
        }
        else if (query.BelongDeptId.HasValue)
        {
            var deptIds = await DeptTree.GetSelfAndChildIdsAsync(fsql, query.BelongDeptId.Value, cancellationToken);
            select = select.Where(a => deptIds.Contains(a.DeptId));
        }

        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, "system:post:list", cancellationToken);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderBy(a => a.PostSort);
        foreach (var order in OrderByMapper.Map<SysPost>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysPostVo
            {
                PostId = a.PostId,
                DeptId = a.DeptId,
                PostCode = a.PostCode,
                PostName = a.PostName,
                PostCategory = a.PostCategory,
                PostSort = a.PostSort,
                Status = a.Status,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>岗位详情 Handler（对应源 selectPostById → selectVoById，无数据权限过滤）</summary>
public sealed class GetSysPostQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysPostQuery, SysPostVo?>
{
    public async ValueTask<SysPostVo?> Handle(GetSysPostQuery query, CancellationToken cancellationToken)
        => await fsql.Select<SysPost>()
            .Where(a => a.PostId == query.PostId)
            .FirstAsync(a => new SysPostVo
            {
                PostId = a.PostId,
                DeptId = a.DeptId,
                PostCode = a.PostCode,
                PostName = a.PostName,
                PostCategory = a.PostCategory,
                PostSort = a.PostSort,
                Status = a.Status,
                Remark = a.Remark,
                CreateTime = a.CreateTime,
                // W8：编辑表单回传做强 CAS 的期望版本
                Version = a.Version
            }, cancellationToken);
}

/// <summary>
/// 岗位下拉 Handler（对应源 optionselect）：
/// 指定 deptId → 按部门查列表（含数据权限）；否则指定 postIds → 按主键查（源 selectPostByIds 无数据权限）；
/// 两者都未指定 → 空列表。
/// </summary>
public sealed class GetSysPostOptionsQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysPostOptionsQuery, IReadOnlyList<SysPostVo>>
{
    public async ValueTask<IReadOnlyList<SysPostVo>> Handle(GetSysPostOptionsQuery query, CancellationToken cancellationToken)
    {
        if (query.DeptId.HasValue)
        {
            var select = fsql.Select<SysPost>().Where(a => a.DeptId == query.DeptId.Value);
            select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
                a => a.DeptId, a => a.CreateBy, "system:post:list", cancellationToken);
            return await select.OrderBy(a => a.PostSort).ToListAsync(a => new SysPostVo
            {
                PostId = a.PostId,
                DeptId = a.DeptId,
                PostCode = a.PostCode,
                PostName = a.PostName,
                PostCategory = a.PostCategory,
                PostSort = a.PostSort,
                Status = a.Status,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);
        }

        if (query.PostIds is { Length: > 0 } postIds)
        {
            return await fsql.Select<SysPost>()
                .Where(a => postIds.Contains(a.PostId))
                .OrderBy(a => a.PostSort)
                .ToListAsync(a => new SysPostVo
                {
                    PostId = a.PostId,
                    DeptId = a.DeptId,
                    PostCode = a.PostCode,
                    PostName = a.PostName,
                    PostCategory = a.PostCategory,
                    PostSort = a.PostSort,
                    Status = a.Status,
                    Remark = a.Remark,
                    CreateTime = a.CreateTime
                }, cancellationToken);
        }

        return [];
    }
}

/// <summary>
/// 部门树查询辅助（源 selectDeptAndChildById）：取部门自身 + 全部后代 id（find_in_set 语义的精确实现）。
/// 只给同层读模型复用，故为 internal。
/// </summary>
internal static class DeptTree
{
    public static async Task<long[]> GetSelfAndChildIdsAsync(IFreeSql fsql, long deptId, CancellationToken ct)
    {
        var token = deptId.ToString(CultureInfo.CurrentCulture);
        var rows = await fsql.Select<SysDept>()
            .Where(a => a.DeptId == deptId || a.Ancestors!.Contains(token))
            .ToListAsync(a => new { a.DeptId, a.Ancestors }, ct);

        var ids = new List<long> { deptId };
        foreach (var row in rows)
        {
            if (row.DeptId != deptId && SysDept.ParseAncestors(row.Ancestors).Contains(deptId))
            {
                ids.Add(row.DeptId);
            }
        }
        return ids.Distinct().ToArray();
    }
}
