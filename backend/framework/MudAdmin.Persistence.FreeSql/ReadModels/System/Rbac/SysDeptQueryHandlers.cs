using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 FreeSql 查询直出；应用层只保留 Query 定义。

/// <summary>
/// 部门列表 Handler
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
/// 排除节点 Handler
/// 取正常状态列表后剔除该节点自身及其所有后代（祖级列表包含该 id 即视为后代）。
/// 固定只返回未停用部门：上级候选不应出现提交必被拒的选项。
/// </summary>
public sealed class GetSysDeptExcludeChildQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysDeptExcludeChildQuery, IReadOnlyList<SysDeptVo>>
{
    public async ValueTask<IReadOnlyList<SysDeptVo>> Handle(GetSysDeptExcludeChildQuery query, CancellationToken cancellationToken)
    {
        var depts = await SysDeptQueries.Query(fsql, currentUser, dataScope, null, null, null, null,
            SystemConstants.Normal, null, null, null, null, cancellationToken);

        return depts
            .Where(d => d.DeptId != query.DeptId
                        && !SysDept.ParseAncestors(d.Ancestors).Contains(query.DeptId))
            .ToList();
    }
}

/// <summary>
/// 部门详情 Handler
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
        // 编辑表单回传做强 CAS 的期望版本（列表共用 Map 不带出，控制契约面）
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
