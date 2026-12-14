using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 FreeSql 查询直出；应用层只保留 Query 定义。

/// <summary>用户分页 Handler</summary>
public sealed class GetSysUserPageQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserPageQuery, PageResult<SysUserVo>>
{
    public async ValueTask<PageResult<SysUserVo>> Handle(GetSysUserPageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysUser>()
            .WhereIf(query.UserId.HasValue, a => a.UserId == query.UserId)
            .WhereIf(!string.IsNullOrEmpty(query.UserName), a => a.UserName.Contains(query.UserName!))
            .WhereIf(!string.IsNullOrEmpty(query.NickName), a => a.NickName.Contains(query.NickName!))
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrEmpty(query.PhoneNumber), a => a.PhoneNumber!.Contains(query.PhoneNumber!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.UserName.Contains(query.Keyword!) ||
                a.NickName.Contains(query.Keyword!) ||
                a.Email!.Contains(query.Keyword!) ||
                a.PhoneNumber!.Contains(query.Keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime < query.EndTime);

        var userIds = UserQueries.ParseIds(query.UserIds);
        if (userIds.Count > 0)
        {
            select = select.Where(a => userIds.Contains(a.UserId));
        }

        var excludeIds = UserQueries.ParseIds(query.ExcludeUserIds);
        if (excludeIds.Count > 0)
        {
            select = select.Where(a => !excludeIds.Contains(a.UserId));
        }

        if (query.DeptId.HasValue)
        {
            // 部门筛选含兼职：先解析关联表用户 id，再回表过滤（禁止把外部查询下推为子查询）
            var deptIds = await DeptTree.GetSelfAndChildIdsAsync(fsql, query.DeptId.Value, cancellationToken);
            var userIdsInDept = await UserQueries.LoadUserIdsByDeptIdsAsync(fsql, deptIds, cancellationToken);
            if (userIdsInDept.Count == 0)
            {
                return PageResult.Build(Array.Empty<SysUserVo>(), 0);
            }
            select = select.Where(a => userIdsInDept.Contains(a.UserId));
        }

        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, "system:user:list", cancellationToken);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderBy(a => a.UserId);
        foreach (var order in OrderByMapper.Map<SysUser>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysUserVo
            {
                UserId = a.UserId,
                DeptId = a.DeptId,
                ManagerId = a.ManagerId,
                UserName = a.UserName,
                NickName = a.NickName,
                UserType = a.UserType,
                Email = a.Email,
                PhoneNumber = a.PhoneNumber,
                Gender = a.Gender,
                Avatar = a.Avatar,
                Status = a.Status,
                LoginIp = a.LoginIp,
                LoginDate = a.LoginDate,
                Remark = a.Remark,
                EmployeeNo = a.EmployeeNo,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime
            }, cancellationToken);

        await UserQueries.FillRowsAsync(fsql, rows, cancellationToken);
        return PageResult.Build(rows, total);
    }
}

/// <summary>
/// 用户详情 Handler
/// 数据范围校验 → 用户 + 已授角色ID + 正常角色列表（非超管目标剔除超管角色）+ 部门岗位与岗位ID。
/// </summary>
public sealed class GetSysUserQueryHandler(
    IFreeSql fsql,
    ISysUserRepository repository,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserQuery, SysUserInfoVo>
{
    public async ValueTask<SysUserInfoVo> Handle(GetSysUserQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAdmin && !await repository.IsVisibleAsync(query.UserId, cancellationToken))
        {
            throw new ServiceException("没有权限访问用户数据！");
        }

        var user = await UserQueries.LoadUserVoAsync(fsql, query.UserId, cancellationToken);
        var info = new SysUserInfoVo { User = user };
        if (user is null)
        {
            return info;
        }

        // 用户自身角色（源 selectUserById → selectRolesByUserId，无数据权限过滤）
        user.Roles = await UserQueries.LoadRolesByUserAsync(fsql, query.UserId, cancellationToken);
        info.RoleIds = user.Roles.Select(r => r.RoleId).ToList();
        // 可授权角色列表（源 selectRoleList(status=正常)，带数据权限）
        info.Roles = await UserQueries.LoadAllRolesAsync(fsql, currentUser, dataScope, query.UserId, cancellationToken);

        if (user.DeptId is { } deptId)
        {
            var postSelect = fsql.Select<SysPost>().Where(a => a.DeptId == deptId);
            postSelect = await postSelect.ApplyDataPermissionAsync(currentUser, dataScope,
                a => a.DeptId, a => a.CreateBy, "system:post:list", cancellationToken);
            info.Posts = await postSelect.OrderBy(a => a.PostSort).ToListAsync(a => new SysPostVo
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

            info.PostIds = (await UserQueries.LoadPostIdsAsync(fsql, query.UserId, cancellationToken)).ToList();
        }

        return info;
    }
}

/// <summary>用户下拉 Handler（仅正常状态，userIds/deptId 可选）</summary>
public sealed class GetSysUserOptionsQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserOptionsQuery, IReadOnlyList<SysUserVo>>
{
    public async ValueTask<IReadOnlyList<SysUserVo>> Handle(GetSysUserOptionsQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysUser>().Where(a => a.Status == SystemConstants.Normal);
        if (query.DeptId.HasValue)
        {
            // 下拉按部门取人含兼职
            var userIdsInDept = await UserQueries.LoadUserIdsByDeptIdsAsync(
                fsql, [query.DeptId.Value], cancellationToken);
            if (userIdsInDept.Count == 0)
            {
                return [];
            }
            select = select.Where(a => userIdsInDept.Contains(a.UserId));
        }

        if (query.UserIds is { Length: > 0 } userIds)
        {
            select = select.Where(a => userIds.Contains(a.UserId));
        }

        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, "system:user:list", cancellationToken);

        var rows = await select.OrderBy(a => a.UserId).ToListAsync(a => new SysUserVo
        {
            UserId = a.UserId,
            DeptId = a.DeptId,
            ManagerId = a.ManagerId,
            UserName = a.UserName,
            NickName = a.NickName,
            UserType = a.UserType,
            Status = a.Status
        }, cancellationToken);
        await UserQueries.FillRowsAsync(fsql, rows, cancellationToken);
        return rows;
    }
}

/// <summary>按部门查询用户 Handler</summary>
public sealed class GetSysUserListByDeptQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserListByDeptQuery, IReadOnlyList<SysUserVo>>
{
    public async ValueTask<IReadOnlyList<SysUserVo>> Handle(GetSysUserListByDeptQuery query, CancellationToken cancellationToken)
    {
        var userIdsInDept = await UserQueries.LoadUserIdsByDeptIdsAsync(
            fsql, [query.DeptId], cancellationToken);
        if (userIdsInDept.Count == 0)
        {
            return [];
        }

        var select = fsql.Select<SysUser>().Where(a => userIdsInDept.Contains(a.UserId));
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, "system:user:list", cancellationToken);

        var rows = await select.OrderBy(a => a.UserId).ToListAsync(a => new SysUserVo
        {
            UserId = a.UserId,
            DeptId = a.DeptId,
            EmployeeNo = a.EmployeeNo,
            ManagerId = a.ManagerId,
            UserName = a.UserName,
            NickName = a.NickName,
            UserType = a.UserType,
            Email = a.Email,
            PhoneNumber = a.PhoneNumber,
            Gender = a.Gender,
            Avatar = a.Avatar,
            Status = a.Status,
            CreateTime = a.CreateTime
        }, cancellationToken);
        await UserQueries.FillRowsAsync(fsql, rows, cancellationToken);
        return rows;
    }
}

/// <summary>用户授权角色回显 Handler（用户 + 带 flag 的全部正常角色）</summary>
public sealed class GetSysUserAuthRoleQueryHandler(
    IFreeSql fsql,
    ISysUserRepository repository,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserAuthRoleQuery, SysUserInfoVo>
{
    public async ValueTask<SysUserInfoVo> Handle(GetSysUserAuthRoleQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAdmin && !await repository.IsVisibleAsync(query.UserId, cancellationToken))
        {
            throw new ServiceException("没有权限访问用户数据！");
        }

        var user = await UserQueries.LoadUserVoAsync(fsql, query.UserId, cancellationToken);
        var roleIds = (await UserQueries.LoadRoleIdsAsync(fsql, query.UserId, cancellationToken)).ToHashSet();
        var roles = await UserQueries.LoadAllRolesAsync(fsql, currentUser, dataScope, query.UserId, cancellationToken);

        foreach (var role in roles)
        {
            role.Flag = roleIds.Contains(role.RoleId);
        }

        return new SysUserInfoVo { User = user, Roles = roles };
    }
}

/// <summary>角色已分配用户列表 Handler</summary>
public sealed class GetSysUserAllocatedPageQueryHandler(
    IFreeSql fsql,
    ISysUserReader userReader,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserAllocatedPageQuery, PageResult<SysUserVo>>
{
    public async ValueTask<PageResult<SysUserVo>> Handle(GetSysUserAllocatedPageQuery query, CancellationToken cancellationToken)
    {
        var userIds = query.RoleId.HasValue
            ? await userReader.GetUserIdsByRoleAsync(query.RoleId.Value, cancellationToken)
            : [];
        return await UserQueries.PageAssignedAsync(fsql, currentUser, dataScope, query.Page, query.UserName,
            query.Status, query.PhoneNumber, userIds, query.RoleId.HasValue, cancellationToken, keyword: query.Keyword);
    }
}

/// <summary>角色未分配用户列表 Handler</summary>
public sealed class GetSysUserUnallocatedPageQueryHandler(
    IFreeSql fsql,
    ISysUserReader userReader,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetSysUserUnallocatedPageQuery, PageResult<SysUserVo>>
{
    public async ValueTask<PageResult<SysUserVo>> Handle(GetSysUserUnallocatedPageQuery query, CancellationToken cancellationToken)
    {
        var assigned = query.RoleId.HasValue
            ? await userReader.GetUserIdsByRoleAsync(query.RoleId.Value, cancellationToken)
            : [];
        return await UserQueries.PageAssignedAsync(fsql, currentUser, dataScope, query.Page, query.UserName,
            query.Status, query.PhoneNumber, assigned, query.RoleId.HasValue, cancellationToken, exclude: true,
            keyword: query.Keyword);
    }
}

/// <summary>
/// 个人中心信息 Handler
/// 忽略数据权限读取本人资料，并附角色组/岗位组（角色名、岗位名逗号拼接）。
/// </summary>
public sealed class GetSysUserProfileQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetSysUserProfileQuery, SysProfileVo>
{
    public async ValueTask<SysProfileVo> Handle(GetSysUserProfileQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var user = await UserQueries.LoadUserVoAsync(fsql, userId, cancellationToken)
                   ?? throw new ServiceException("用户不存在");

        var roles = await UserQueries.LoadRolesByUserAsync(fsql, userId, cancellationToken);
        var postNames = await fsql.Select<SysPost, SysUserPost>()
            .LeftJoin((p, up) => p.PostId == up.PostId)
            .Where((p, up) => up.UserId == userId)
            .OrderBy((p, up) => p.PostSort)
            .ToListAsync((p, up) => p.PostName, cancellationToken);

        return new SysProfileVo
        {
            User = new SysProfileUserVo
            {
                UserId = user.UserId,
                DeptId = user.DeptId,
                UserName = user.UserName,
                NickName = user.NickName,
                UserType = user.UserType,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                Gender = user.Gender,
                Avatar = user.Avatar,
                LoginIp = user.LoginIp,
                LoginDate = user.LoginDate,
                DeptName = user.DeptName
            },
            RoleGroup = string.Join(',', roles.Select(r => r.RoleName)),
            PostGroup = string.Join(',', postNames)
        };
    }
}

/// <summary>
/// 用户导出 Handler
/// 与列表同筛选 + 数据权限，不分页；部门名/部门负责人在内存中补齐（避免多表 join 与数据权限列冲突）。
/// </summary>
public sealed class GetSysUserExportQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : IQueryHandler<GetSysUserExportQuery, IReadOnlyList<SysUserExportVo>>
{
    public async ValueTask<IReadOnlyList<SysUserExportVo>> Handle(GetSysUserExportQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        var select = fsql.Select<SysUser>()
            .WhereIf(filter.UserId.HasValue, a => a.UserId == filter.UserId)
            .WhereIf(!string.IsNullOrEmpty(filter.UserName), a => a.UserName.Contains(filter.UserName!))
            .WhereIf(!string.IsNullOrEmpty(filter.NickName), a => a.NickName.Contains(filter.NickName!))
            .WhereIf(!string.IsNullOrEmpty(filter.Status), a => a.Status == filter.Status)
            .WhereIf(!string.IsNullOrEmpty(filter.PhoneNumber), a => a.PhoneNumber!.Contains(filter.PhoneNumber!))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Keyword), a =>
                a.UserName.Contains(filter.Keyword!) ||
                a.NickName.Contains(filter.Keyword!) ||
                a.Email!.Contains(filter.Keyword!) ||
                a.PhoneNumber!.Contains(filter.Keyword!))
            .WhereIf(filter.BeginTime.HasValue, a => a.CreateTime >= filter.BeginTime)
            .WhereIf(filter.EndTime.HasValue, a => a.CreateTime < filter.EndTime);

        var userIds = UserQueries.ParseIds(filter.UserIds);
        if (userIds.Count > 0)
        {
            select = select.Where(a => userIds.Contains(a.UserId));
        }

        var excludeIds = UserQueries.ParseIds(filter.ExcludeUserIds);
        if (excludeIds.Count > 0)
        {
            select = select.Where(a => !excludeIds.Contains(a.UserId));
        }

        if (filter.DeptId.HasValue)
        {
            // 导出与列表同筛选口径：部门筛选含兼职
            var deptIds = await DeptTree.GetSelfAndChildIdsAsync(fsql, filter.DeptId.Value, cancellationToken);
            var userIdsInDept = await UserQueries.LoadUserIdsByDeptIdsAsync(fsql, deptIds, cancellationToken);
            if (userIdsInDept.Count == 0)
            {
                return [];
            }
            select = select.Where(a => userIdsInDept.Contains(a.UserId));
        }

        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, "system:user:list", cancellationToken);

        var users = await select.OrderBy(a => a.UserId).ToListAsync(cancellationToken);
        if (users.Count == 0)
        {
            return [];
        }

        // 导出“部门”列 = 主部门 + 兼职（分号分隔），与导入列对称，保证导出→导入闭环
        var userDeptMap = await UserQueries.LoadDeptIdsMapAsync(fsql,
            users.Select(user => user.UserId).ToArray(), cancellationToken);
        var deptIdsOfUsers = userDeptMap.Values.SelectMany(list => list).Distinct().ToArray();
        var depts = deptIdsOfUsers.Length == 0
            ? []
            : await fsql.Select<SysDept>().Where(a => deptIdsOfUsers.Contains(a.DeptId)).ToListAsync(cancellationToken);
        var deptMap = depts.ToDictionary(a => a.DeptId);

        var leaderIds = depts.Where(a => a.Leader.HasValue).Select(a => a.Leader!.Value).Distinct().ToArray();
        var leaderNames = leaderIds.Length == 0
            ? []
            : (await fsql.Select<SysUser>().Where(a => leaderIds.Contains(a.UserId))
                .ToListAsync(a => new { a.UserId, a.NickName }, cancellationToken))
              .ToDictionary(a => a.UserId, a => a.NickName);

        return users.Select(user =>
        {
            var dept = user.DeptId.HasValue && deptMap.TryGetValue(user.DeptId.Value, out var d) ? d : null;
            var deptIds = userDeptMap.GetValueOrDefault(user.UserId);
            var deptNames = deptIds is { Count: > 0 }
                ? string.Join(';', deptIds.Where(deptMap.ContainsKey).Select(id => deptMap[id].DeptName))
                : dept?.DeptName;
            return new SysUserExportVo
            {
                UserId = user.UserId,
                UserName = user.UserName,
                DeptName = deptNames,
                NickName = user.NickName,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                Gender = user.Gender,
                Status = user.Status,
                LoginIp = user.LoginIp,
                LoginDate = user.LoginDate,
                LeaderName = dept?.Leader is { } leaderId && leaderNames.TryGetValue(leaderId, out var name)
                    ? name
                    : null
            };
        }).ToList();
    }
}

/// <summary>用户读侧共享查询（详情/授权回显/角色用户列表复用）</summary>
internal static class UserQueries
{
    public static IReadOnlyList<long> ParseIds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var list = new List<long>();
        foreach (var item in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(item, out var id) && id > 0)
            {
                list.Add(id);
            }
        }
        return list;
    }

    public static async Task<SysUserVo?> LoadUserVoAsync(IFreeSql fsql, long userId, CancellationToken cancellationToken)
    {
        var vo = await fsql.Select<SysUser>()
            .Where(a => a.UserId == userId)
            .FirstAsync(a => new SysUserVo
            {
                UserId = a.UserId,
                DeptId = a.DeptId,
                EmployeeNo = a.EmployeeNo,
                ManagerId = a.ManagerId,
                UserName = a.UserName,
                NickName = a.NickName,
                UserType = a.UserType,
                Email = a.Email,
                PhoneNumber = a.PhoneNumber,
                Gender = a.Gender,
                Avatar = a.Avatar,
                Status = a.Status,
                LoginIp = a.LoginIp,
                LoginDate = a.LoginDate,
                Remark = a.Remark,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime,
                // 编辑表单回传做强 CAS 的期望版本
                Version = a.Version
            }, cancellationToken);

        if (vo is not null)
        {
            var deptMap = await LoadDeptIdsMapAsync(fsql, [userId], cancellationToken);
            var deptIds = deptMap.GetValueOrDefault(userId);
            FillDeptInfo(vo, deptIds);
            if (deptIds is { Count: > 0 })
            {
                var nameMap = (await fsql.Select<SysDept>()
                    .Where(a => deptIds.Contains(a.DeptId))
                    .ToListAsync(a => new { a.DeptId, a.DeptName }, cancellationToken))
                    .ToDictionary(row => row.DeptId, row => row.DeptName!);
                SetDeptNames(vo, nameMap);
            }
        }
        return vo;
    }

    /// <summary>按部门集合反查用户 id（含兼职），用于部门筛选，避免把关联表查询下推到主表表达式。</summary>
    public static async Task<IReadOnlyList<long>> LoadUserIdsByDeptIdsAsync(IFreeSql fsql,
        IReadOnlyCollection<long> deptIds, CancellationToken cancellationToken)
    {
        var ids = (deptIds as long[] ?? deptIds.ToArray()).Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysUserDept>()
            .Where(a => ids.Contains(a.DeptId))
            .ToListAsync(a => a.UserId, cancellationToken);
        return rows.Distinct().ToArray();
    }

    /// <summary>批量读取用户部门集合（主部门置首，其余按部门 id 升序）；无关联行时为空集。</summary>
    public static async Task<Dictionary<long, List<long>>> LoadDeptIdsMapAsync(IFreeSql fsql,
        IReadOnlyCollection<long> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds as long[] ?? userIds.ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysUserDept>()
            .Where(a => ids.Contains(a.UserId))
            .ToListAsync(a => new { a.UserId, a.DeptId, a.IsPrimary }, cancellationToken);
        return rows.GroupBy(row => row.UserId).ToDictionary(
            group => group.Key,
            group => group.OrderByDescending(row => row.IsPrimary == SysUserDept.PrimaryFlag)
                .ThenBy(row => row.DeptId)
                .Select(row => row.DeptId)
                .ToList());
    }

    /// <summary>回填部门集合与部门名（主部门 + 兼职，逗号分隔）；无集合时保留主部门名翻译结果。</summary>
    public static void FillDeptInfo(SysUserVo vo, List<long>? deptIds)
    {
        if (deptIds is not null)
        {
            vo.DeptIds = deptIds;
            vo.DeptNames = null;
        }
    }

    /// <summary>设置完整部门名（主部门 + 兼职，逗号分隔）与兼职标签名。</summary>
    public static void SetDeptNames(SysUserVo vo, IReadOnlyDictionary<long, string> deptNames)
    {
        if (vo.DeptIds is not { Count: > 0 })
        {
            return;
        }

        var pairs = vo.DeptIds
            .Select(id => (id, name: deptNames.GetValueOrDefault(id)))
            .Where(pair => pair.name is not null)
            .ToList();
        if (pairs.Count == 0)
        {
            return;
        }

        var primaryId = vo.DeptIds[0];
        vo.DeptNames = string.Join(',', pairs.Select(pair => pair.name));
        vo.PartTimeDeptNames = pairs.Where(pair => pair.id != primaryId).Select(pair => pair.name!).ToList();
    }

    /// <summary>批量回填一页用户Vo的部门集合与部门名。</summary>
    public static async Task FillRowsAsync(IFreeSql fsql, IReadOnlyList<SysUserVo> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var deptMap = await LoadDeptIdsMapAsync(fsql, rows.Select(row => row.UserId).ToArray(), cancellationToken);
        var allDeptIds = deptMap.Values.SelectMany(list => list).Distinct().ToArray();
        var nameMap = allDeptIds.Length == 0
            ? new Dictionary<long, string>()
            : (await fsql.Select<SysDept>().Where(a => allDeptIds.Contains(a.DeptId))
                .ToListAsync(a => new { a.DeptId, a.DeptName }, cancellationToken))
                .ToDictionary(x => x.DeptId, x => x.DeptName!);

        foreach (var row in rows)
        {
            var list = deptMap.GetValueOrDefault(row.UserId);
            if (list is not null)
            {
                row.DeptIds = list;
            }
            SetDeptNames(row, nameMap);
        }
    }

    public static async Task<IReadOnlyList<long>> LoadRoleIdsAsync(IFreeSql fsql, long userId, CancellationToken cancellationToken)
        => await fsql.Select<SysUserRole>().Where(a => a.UserId == userId).ToListAsync(a => a.RoleId, cancellationToken);

    public static async Task<IReadOnlyList<long>> LoadPostIdsAsync(IFreeSql fsql, long userId, CancellationToken cancellationToken)
        => await fsql.Select<SysUserPost>().Where(a => a.UserId == userId).ToListAsync(a => a.PostId, cancellationToken);

    /// <summary>用户已授角色（源 selectRolesByUserId：无数据权限过滤，不筛角色状态）</summary>
    public static async Task<List<SysRoleVo>> LoadRolesByUserAsync(IFreeSql fsql, long userId,
        CancellationToken cancellationToken)
    {
        var roleIds = await LoadRoleIdsAsync(fsql, userId, cancellationToken);
        if (roleIds.Count == 0)
        {
            return [];
        }

        var entities = await fsql.Select<SysRole>()
            .Where(a => roleIds.Contains(a.RoleId))
            .OrderBy(a => a.RoleSort)
            .ToListAsync(cancellationToken);
        return entities.Select(ToRoleVo).ToList();
    }

    /// <summary>全部正常角色（源 selectRoleList(status=正常)；非超管目标剔除超管角色）</summary>
    public static async Task<List<SysRoleVo>> LoadAllRolesAsync(IFreeSql fsql, ICurrentUser currentUser,
        IDataScopeService dataScope, long targetUserId, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysRole>().Where(a => a.Status == SystemConstants.Normal);
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.CreateDept, a => a.CreateBy, "system:role:list", cancellationToken);

        var entities = await select.OrderBy(a => a.RoleSort).OrderBy(a => a.CreateTime).ToListAsync(cancellationToken);
        var roles = entities.Select(ToRoleVo).ToList();

        return targetUserId == SystemConstants.SuperAdminUserId
            ? roles
            : roles.Where(r => !r.SuperAdmin).ToList();
    }

    /// <summary>角色用户分页（已分配/未分配共用；exclude=true 时排除给定用户）</summary>
    public static async Task<PageResult<SysUserVo>> PageAssignedAsync(IFreeSql fsql, ICurrentUser currentUser,
        IDataScopeService dataScope, PageQuery page, string? userName, string? status, string? phoneNumber,
        IReadOnlyList<long> userIds, bool restrictByRole, CancellationToken cancellationToken, bool exclude = false,
        string? keyword = null)
    {
        var select = fsql.Select<SysUser>()
            .WhereIf(!string.IsNullOrEmpty(userName), a => a.UserName.Contains(userName!))
            .WhereIf(!string.IsNullOrEmpty(status), a => a.Status == status)
            .WhereIf(!string.IsNullOrEmpty(phoneNumber), a => a.PhoneNumber!.Contains(phoneNumber!))
            .WhereIf(!string.IsNullOrWhiteSpace(keyword), a =>
                a.UserName.Contains(keyword!) ||
                a.NickName!.Contains(keyword!) ||
                a.PhoneNumber!.Contains(keyword!) ||
                a.Email!.Contains(keyword!));

        if (restrictByRole)
        {
            var ids = userIds as long[] ?? userIds.ToArray();
            select = exclude
                ? select.Where(a => !ids.Contains(a.UserId))
                : select.Where(a => ids.Contains(a.UserId));
        }

        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.CreateBy, "system:user:list", cancellationToken);

        var pageRequest = PageRequest.Of(page);
        var total = await select.CountAsync(cancellationToken);

        var rows = await select.OrderBy(a => a.UserId)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysUserVo
            {
                UserId = a.UserId,
                DeptId = a.DeptId,
                EmployeeNo = a.EmployeeNo,
                ManagerId = a.ManagerId,
                UserName = a.UserName,
                NickName = a.NickName,
                UserType = a.UserType,
                Email = a.Email,
                PhoneNumber = a.PhoneNumber,
                Gender = a.Gender,
                Avatar = a.Avatar,
                Status = a.Status,
                CreateTime = a.CreateTime
            }, cancellationToken);

        await FillRowsAsync(fsql, rows, cancellationToken);
        return PageResult.Build(rows, total);
    }

    private static SysRoleVo ToRoleVo(SysRole a) => new()
    {
        RoleId = a.RoleId,
        RoleName = a.RoleName,
        RoleKey = a.RoleKey,
        RoleSort = a.RoleSort,
        DataScope = a.DataScope,
        MenuCheckStrictly = a.MenuCheckStrictly,
        DeptCheckStrictly = a.DeptCheckStrictly,
        Status = a.Status,
        Remark = a.Remark,
        CreateTime = a.CreateTime
    };
}
