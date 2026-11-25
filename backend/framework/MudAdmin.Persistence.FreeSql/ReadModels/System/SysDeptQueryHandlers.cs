using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 FreeSql 查询直出；应用层只保留 Query 定义。

/// <summary>
/// 部门列表 Handler（对应源 selectDeptList）：
/// deptId/parentId 等值、名称/类别模糊、状态等值、belongDeptId 部门树、创建时间区间；
/// 排序 ancestors/parentId/orderNum/deptId 升序；数据权限仅 dept_id 列（与源注解一致）。
/// </summary>
public sealed class GetSysDeptListQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysDeptListQuery, IReadOnlyList<SysDeptVo>>
{
    public async ValueTask<IReadOnlyList<SysDeptVo>> Handle(GetSysDeptListQuery query, CancellationToken cancellationToken)
        => await SysDeptQueries.Query(fsql, currentUser, dataScope, query.DeptId, query.ParentId, query.DeptName,
            query.DeptCategory, query.Status, query.BelongDeptId, query.BeginTime, query.EndTime, query.Keyword, cancellationToken);
}

/// <summary>
/// 排除节点 Handler（对应源 GET /system/dept/list/exclude/{deptId}）：
/// 取全量列表后剔除该节点自身及其所有后代（祖级列表包含该 id 即视为后代）。
/// </summary>
public sealed class GetSysDeptExcludeChildQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysDeptExcludeChildQuery, IReadOnlyList<SysDeptVo>>
{
    public async ValueTask<IReadOnlyList<SysDeptVo>> Handle(GetSysDeptExcludeChildQuery query, CancellationToken cancellationToken)
    {
        var depts = await SysDeptQueries.Query(fsql, currentUser, dataScope, null, null, null, null, null, null,
            null, null, null, cancellationToken);

        return depts
            .Where(d => d.DeptId != query.DeptId
                        && !SysDept.ParseAncestors(d.Ancestors).Contains(query.DeptId))
            .ToList();
    }
}

/// <summary>
/// 部门详情 Handler（对应源 selectDeptById + 控制器前置 checkDeptDataScope）：
/// 先做数据范围校验（超管放行），再取详情并回填 parentName。
/// </summary>
public sealed class GetSysDeptQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    ISysDeptRepository repository)
    : IQueryHandler<GetSysDeptQuery, SysDeptVo?>
{
    public async ValueTask<SysDeptVo?> Handle(GetSysDeptQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAdmin && !await repository.IsVisibleAsync(query.DeptId, cancellationToken))
        {
            throw new ServiceException("没有权限访问部门数据！");
        }

        var entity = await fsql.Select<SysDept>().Where(a => a.DeptId == query.DeptId).FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var vo = SysDeptQueries.Map(entity);
        // W8：编辑表单回传做强 CAS 的期望版本（列表共用 Map 不带出，控制契约面）
        vo.Version = entity.Version;
        if (entity.ParentId > 0)
        {
            vo.ParentName = await fsql.Select<SysDept>()
                .Where(a => a.DeptId == entity.ParentId)
                .ToOneAsync(a => a.DeptName, cancellationToken);
        }
        return vo;
    }
}

/// <summary>
/// 部门下拉 Handler（对应源 selectDeptByIds）：仅正常状态，deptIds 可选，按祖级/排序升序；
/// 源端复用 selectDeptList（带 @DataPermission）故同样叠加部门数据权限。
/// </summary>
public sealed class GetSysDeptOptionsQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysDeptOptionsQuery, IReadOnlyList<SysDeptVo>>
{
    public async ValueTask<IReadOnlyList<SysDeptVo>> Handle(GetSysDeptOptionsQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysDept>().Where(a => a.Status == SystemConstants.Normal);
        if (query.DeptIds is { Length: > 0 } deptIds)
        {
            select = select.Where(a => deptIds.Contains(a.DeptId));
        }

        select = await select.ApplyDeptDataPermissionAsync(currentUser, dataScope, a => a.DeptId,
            "system:dept:list", cancellationToken);

        var rows = await select
            .OrderBy(a => a.Ancestors)
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .OrderBy(a => a.DeptId)
            .ToListAsync(cancellationToken);

        return rows.Select(SysDeptQueries.Map).ToList();
    }
}

/// <summary>
/// 部门下拉树 Handler（对应源 selectDeptTreeList + buildDeptTreeSelect）：
/// 先按条件查列表（含数据权限），再构建多根树（源 buildMultiRoot：父节点不在结果集中的节点作为根）。
/// </summary>
public sealed class GetSysDeptTreeQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysDeptTreeQuery, IReadOnlyList<SysDeptTreeVo>>
{
    public async ValueTask<IReadOnlyList<SysDeptTreeVo>> Handle(GetSysDeptTreeQuery query, CancellationToken cancellationToken)
    {
        var depts = await SysDeptQueries.Query(fsql, currentUser, dataScope, query.DeptId, query.ParentId,
            query.DeptName, query.DeptCategory, query.Status, query.BelongDeptId, null, null, null, cancellationToken);
        return SysDeptQueries.BuildTree(depts);
    }
}

/// <summary>部门读侧共享查询（列表/树/排除节点复用，避免三处重复过滤条件）</summary>
internal static class SysDeptQueries
{
    public static async Task<IReadOnlyList<SysDeptVo>> Query(
        IFreeSql fsql,
        ICurrentUser currentUser,
        IDataScopeService dataScope,
        long? deptId,
        long? parentId,
        string? deptName,
        string? deptCategory,
        string? status,
        long? belongDeptId,
        DateTime? beginTime,
        DateTime? endTime,
        string? keyword,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysDept>()
            .WhereIf(deptId.HasValue, a => a.DeptId == deptId)
            .WhereIf(parentId.HasValue, a => a.ParentId == parentId)
            .WhereIf(!string.IsNullOrEmpty(deptName), a => a.DeptName.Contains(deptName!))
            .WhereIf(!string.IsNullOrEmpty(deptCategory), a => a.DeptCategory!.Contains(deptCategory!))
            .WhereIf(!string.IsNullOrEmpty(status), a => a.Status == status)
            .WhereIf(!string.IsNullOrWhiteSpace(keyword), a =>
                a.DeptName.Contains(keyword!) ||
                a.Phone!.Contains(keyword!) ||
                a.Email!.Contains(keyword!))
            .WhereIf(beginTime.HasValue, a => a.CreateTime >= beginTime)
            .WhereIf(endTime.HasValue, a => a.CreateTime < endTime);

        if (belongDeptId.HasValue)
        {
            var ids = await DeptTree.GetSelfAndChildIdsAsync(fsql, belongDeptId.Value, cancellationToken);
            select = select.Where(a => ids.Contains(a.DeptId));
        }

        select = await select.ApplyDeptDataPermissionAsync(currentUser, dataScope, a => a.DeptId,
            "system:dept:list", cancellationToken);

        var rows = await select
            .OrderBy(a => a.Ancestors)
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .OrderBy(a => a.DeptId)
            .ToListAsync(cancellationToken);

        return rows.Select(Map).ToList();
    }

    public static SysDeptVo Map(SysDept a) => new()
    {
        DeptId = a.DeptId,
        ParentId = a.ParentId,
        Ancestors = a.Ancestors,
        DeptName = a.DeptName,
        DeptCategory = a.DeptCategory,
        OrderNum = a.OrderNum,
        Leader = a.Leader,
        Phone = a.Phone,
        Email = a.Email,
        Status = a.Status,
        CreateTime = a.CreateTime
    };

    /// <summary>多根树构建（对应源 hutool TreeUtil.build 的 buildMultiRoot 语义）</summary>
    public static IReadOnlyList<SysDeptTreeVo> BuildTree(IReadOnlyList<SysDeptVo> depts)
    {
        if (depts.Count == 0)
        {
            return [];
        }

        var byParent = depts.GroupBy(d => d.ParentId ?? 0).ToDictionary(g => g.Key, g => g.ToList());
        var ids = depts.Select(d => d.DeptId).ToHashSet();

        var result = new List<SysDeptTreeVo>();
        foreach (var rootParentId in depts.Select(d => d.ParentId ?? 0).Where(id => !ids.Contains(id)).Distinct())
        {
            if (byParent.TryGetValue(rootParentId, out var roots))
            {
                foreach (var root in roots)
                {
                    result.Add(BuildNode(root, byParent, 0));
                }
            }
        }
        return result;
    }

    private static SysDeptTreeVo BuildNode(SysDeptVo vo, Dictionary<long, List<SysDeptVo>> byParent, int depth)
    {
        var node = new SysDeptTreeVo
        {
            Id = vo.DeptId,
            ParentId = vo.ParentId ?? 0,
            Label = vo.DeptName,
            Weight = vo.OrderNum ?? 0,
            Extra = new Dictionary<string, object?> { ["disabled"] = vo.Status == SystemConstants.Disable }
        };

        // 深度保护：源端为树构建，正常数据不会成环；这里避免脏数据导致无限递归
        if (depth < 32 && byParent.TryGetValue(vo.DeptId, out var children))
        {
            foreach (var child in children)
            {
                node.Children.Add(BuildNode(child, byParent, depth + 1));
            }
        }
        return node;
    }
}
