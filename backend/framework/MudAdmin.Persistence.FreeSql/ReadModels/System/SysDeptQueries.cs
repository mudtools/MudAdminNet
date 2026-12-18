using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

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
            var ids = await DeptTreeHelper.GetSelfAndChildIdsAsync(fsql, belongDeptId.Value, cancellationToken);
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

    /// <summary>多根树构建</summary>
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
