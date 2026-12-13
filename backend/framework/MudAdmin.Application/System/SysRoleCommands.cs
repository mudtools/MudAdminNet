using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Application.System;

/// <summary>新增角色（对应源 POST /system/role；内置管理员标识符禁用 + 名称/权限字符唯一 + 菜单授权）</summary>
public sealed record AddSysRoleCommand(SysRoleBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改角色基础信息（对应源 PUT /system/role；不含菜单与数据权限）</summary>
public sealed record UpdateSysRoleCommand(SysRoleBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 按域重建角色菜单授权（对应源 PUT /system/role/permission 的菜单部分，按域拆分）：
/// 只替换指定域关联；返回提交后的角色新版本号，供前端连续保存其他页签时回写。
/// </summary>
public sealed record UpdateSysRoleMenusCommand(SysRoleMenusBo Body) : ICommand<int>, ITransactionalCommand;

/// <summary>
/// 修改角色数据权限（对应源 PUT /system/role/permission 的数据权限部分，按域拆分）：
/// 数据范围 + 自定义部门范围；返回提交后的角色新版本号。
/// </summary>
public sealed record UpdateSysRoleDataScopeCommand(SysRoleDataScopeBo Body) : ICommand<int>, ITransactionalCommand;

/// <summary>修改角色状态（对应源 PUT /system/role/changeStatus）</summary>
public sealed record ChangeSysRoleStatusCommand(SysRoleBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除角色（对应源 DELETE /system/role/{roleIds}；已分配/内置角色禁止删除）</summary>
public sealed record DeleteSysRoleCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>角色用例的公共守卫（内置角色保护 + 数据范围校验，对应源 checkRoleAllowed/checkRoleDataScope）</summary>
internal static class SysRoleGuards
{
    /// <summary>内置超级管理员角色不可编辑/删除；新增不可占用 @superadmin 标识符</summary>
    public static Task EnsureAllowedAsync(ISysRoleRepository repository, SysRoleBo body,
        bool loadExisting = true, CancellationToken ct = default)
        => EnsureAllowedAsync(repository, body.RoleId, body.RoleKey, loadExisting, ct);

    /// <summary>同上（按域授权等不含 RoleKey 的入参复用同一守卫）</summary>
    public static async Task EnsureAllowedAsync(ISysRoleRepository repository, long? roleId, string? roleKey,
        bool loadExisting = true, CancellationToken ct = default)
    {
        if (roleId == SystemConstants.SuperAdminRoleId)
        {
            throw new ServiceException("不允许操作超级管理员角色");
        }

        if (roleId is not { } id)
        {
            if (SysRole.IsSuperAdminKey(roleKey))
            {
                throw new ServiceException("不允许使用系统内置管理员角色标识符!");
            }
            return;
        }

        if (!loadExisting)
        {
            if (SysRole.IsSuperAdminKey(roleKey))
            {
                throw new ServiceException("不允许使用系统内置管理员角色标识符!");
            }
            return;
        }

        // 修改：原标识符为内置管理员则不可改；改为内置标识符同样禁止
        var existing = await repository.GetAsync(id, ct);
        if (existing is null)
        {
            return;
        }
        if (string.Equals(existing.RoleKey, roleKey, StringComparison.Ordinal))
        {
            return;
        }
        if (SysRole.IsSuperAdminKey(existing.RoleKey))
        {
            throw new ServiceException("不允许修改系统内置管理员角色标识符!");
        }
        if (SysRole.IsSuperAdminKey(roleKey))
        {
            throw new ServiceException("不允许使用系统内置管理员角色标识符!");
        }
    }

    /// <summary>数据范围校验（源 checkRoleDataScope：可见数量与请求数量不一致即越权）</summary>
    public static async Task EnsureDataScopeAsync(ISysRoleRepository repository, ICurrentUser currentUser,
        IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
    {
        if (roleIds.Count == 0 || currentUser.IsAdmin)
        {
            return;
        }
        if (await repository.CountVisibleAsync(roleIds, ct) != roleIds.Count)
        {
            throw new ServiceException("没有权限访问部分角色数据！");
        }
    }

    /// <summary>
    /// authUser 系列统一守卫（源 checkRoleDataScope + 超管角色保护 + 目标用户数据范围）：
    /// 角色存在性（GetAsync 已叠加数据权限，不存在与不可见同文案防枚举）→ 超管角色保护 →
    /// 角色数据范围 → 目标用户数据范围（非超管不可给不可见用户授予/剥夺角色）。
    /// </summary>
    public static async Task EnsureAuthOperableAsync(ISysRoleRepository roleRepository,
        ISysUserRepository userRepository, ICurrentUser currentUser, long roleId,
        IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        var role = await roleRepository.GetAsync(roleId, ct)
                   ?? throw new ServiceException("角色不存在或不可见");
        if (role.IsSuperAdmin && !currentUser.IsAdmin)
        {
            throw new ServiceException("不允许操作超级管理员角色");
        }
        await EnsureDataScopeAsync(roleRepository, currentUser, [roleId], ct);

        var ids = userIds as long[] ?? userIds.ToArray();
        if (ids.Length == 0 || currentUser.IsAdmin)
        {
            return;
        }
        if (await userRepository.CountVisibleAsync(ids, ct) != ids.Length)
        {
            throw new ServiceException("没有权限访问用户数据");
        }
    }
}

/// <summary>新增角色 Handler：内置保护 → 名称唯一 → 权限字符唯一 → 聚合工厂 → 落库（菜单授权由按域接口单独完成）</summary>
public sealed class AddSysRoleCommandHandler(ISysRoleRepository repository)
    : ICommandHandler<AddSysRoleCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysRoleCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        await SysRoleGuards.EnsureAllowedAsync(repository, body, loadExisting: false, cancellationToken);

        // 插入前清理同权限字符墓碑行，避免唯一索引 (role_key, del_flag) 被已删数据占用
        if (body.RoleKey is not null)
        {
            await repository.PurgeDeletedAsync(body.RoleKey, cancellationToken);
        }
        if (body.RoleName is not null && await repository.ExistsByNameAsync(body.RoleName, null, cancellationToken))
        {
            throw new ServiceException($"新增角色'{body.RoleName}'失败，角色名称已存在");
        }
        if (body.RoleKey is not null && await repository.ExistsByKeyAsync(body.RoleKey, null, cancellationToken))
        {
            throw new ServiceException($"新增角色'{body.RoleName}'失败，角色权限已存在");
        }

        var entity = SysRole.Create(body.RoleName, body.RoleKey, body.RoleSort ?? 0, body.DataScope,
            body.MenuCheckStrictly, body.DeptCheckStrictly, body.Status, body.Remark);
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }
}

/// <summary>
/// 修改角色基础信息 Handler（对应源 updateRoleBaseInfo + 控制器前置校验）：
/// 内置保护 → 数据范围 → 名称/权限字符唯一 → 已分配禁止停用 → 领域行为更新。
/// </summary>
public sealed class UpdateSysRoleCommandHandler(ISysRoleRepository repository, ISysUserReader userReader,
    ICurrentUser currentUser, IUserSessionManager sessionManager)
    : ICommandHandler<UpdateSysRoleCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysRoleCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.RoleId is not { } roleId)
        {
            throw new ServiceException("角色主键不能为空");
        }

        await SysRoleGuards.EnsureAllowedAsync(repository, body, loadExisting: true, cancellationToken);
        await SysRoleGuards.EnsureDataScopeAsync(repository, currentUser, [roleId], cancellationToken);

        if (body.RoleName is not null && await repository.ExistsByNameAsync(body.RoleName, roleId, cancellationToken))
        {
            throw new ServiceException($"修改角色'{body.RoleName}'失败，角色名称已存在");
        }
        if (body.RoleKey is not null && await repository.ExistsByKeyAsync(body.RoleKey, roleId, cancellationToken))
        {
            throw new ServiceException($"修改角色'{body.RoleName}'失败，角色权限已存在");
        }
        if (body.Status == SystemConstants.Disable && await userReader.CountByRoleAsync(roleId, cancellationToken) > 0)
        {
            throw new ServiceException("角色已分配，不能禁用!");
        }

        var entity = await repository.GetAsync(roleId, cancellationToken)
                     ?? throw new ServiceException($"修改角色'{body.RoleName}'失败，请联系管理员");
        // 编辑主链强 CAS——期望版本来自客户端提交，检测表单停留期间他人修改
        entity.MarkExpectedVersion(body.Version);
        entity.UpdateDetails(body.RoleName, body.RoleKey, body.RoleSort, body.Status, body.Remark);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        // 权限字符变更影响会话 RolePermission：即时刷新该角色全部在线会话
        await sessionManager.RefreshByRoleAsync(roleId, cancellationToken);
        return null;
    }
}

/// <summary>
/// 按域重建角色菜单授权 Handler：
/// 内置保护 → 数据范围 → 域参数校验 → 强 CAS（版本回传）→ 域一致性校验 → 只读依赖补齐 → 按域替换 → 刷新在线会话。
/// 不做目录祖先补齐：路由读侧已按 ExpandWithAncestors 闭包，写侧补祖先会破坏 menuCheckStrictly 回显。
/// </summary>
public sealed partial class UpdateSysRoleMenusCommandHandler(ISysRoleRepository repository, ISysMenuReader menuReader,
    ICurrentUser currentUser, IUserSessionManager sessionManager, ILogger<UpdateSysRoleMenusCommandHandler> logger)
    : ICommandHandler<UpdateSysRoleMenusCommand, int>
{
    public async ValueTask<int> Handle(UpdateSysRoleMenusCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.RoleId is not { } roleId)
        {
            throw new ServiceException("角色主键不能为空");
        }
        var domain = body.Domain?.Trim();
        if (domain is not (SysMenuDomains.Admin or SysMenuDomains.Biz))
        {
            throw new ServiceException("菜单所属域非法");
        }

        await SysRoleGuards.EnsureAllowedAsync(repository, roleId, roleKey: null, loadExisting: true, ct: cancellationToken);
        await SysRoleGuards.EnsureDataScopeAsync(repository, currentUser, [roleId], cancellationToken);

        var entity = await repository.GetAsync(roleId, cancellationToken)
                     ?? throw new ServiceException($"修改角色'{body.RoleName}'权限失败，请联系管理员");
        // 强 CAS——期望版本来自客户端提交，检测权限表单停留期间他人修改
        entity.MarkExpectedVersion(body.Version);
        entity.UpdateMenuSettings(body.MenuCheckStrictly);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        // 存在性 + 域一致性：授权者的功能权限已是边界，不再叠加数据可见性过滤
        var menuIds = body.MenuIds ?? [];
        if (menuIds.Length > 0
            && await menuReader.CountInDomainAsync(domain, menuIds, cancellationToken) != menuIds.Distinct().Count())
        {
            throw new ServiceException("包含不存在、已删除或不属于该域的菜单");
        }
        // 只读依赖补齐：让补码落库、可回显、可审计（登录期还会兜底展开，防止历史授权缺环）
        var effectiveMenuIds = await ExpandDependenciesAsync(domain, roleId, menuIds, cancellationToken);
        await repository.ReplaceMenusAsync(roleId, domain, effectiveMenuIds, cancellationToken);
        // 授权变更：即时刷新该角色全部在线会话
        await sessionManager.RefreshByRoleAsync(roleId, cancellationToken);
        return entity.Version ?? 0;
    }

    /// <summary>
    /// 按本次提交菜单的权限码补齐只读依赖按钮（同域）：
    /// 反查 0 条或多条都视为种子配置错误，直接抛业务异常，不允许静默降级。
    /// </summary>
    private async Task<long[]> ExpandDependenciesAsync(string domain, long roleId, long[] menuIds,
        CancellationToken cancellationToken)
    {
        if (menuIds.Length == 0)
        {
            return menuIds;
        }

        var perms = await menuReader.GetMenuPermsAsync(domain, menuIds, cancellationToken);
        var added = PermissionDependencyExpander.ExpandWithSource(perms);
        if (added.Count == 0)
        {
            return menuIds;
        }

        var expanded = menuIds.ToList();
        foreach (var (code, sources) in added)
        {
            var hits = await menuReader.GetMenuIdsByPermsAsync(domain, [code], cancellationToken);
            if (hits.Count == 0)
            {
                throw new ServiceException($"依赖权限缺少按钮配置：{code}");
            }
            if (hits.Count > 1)
            {
                throw new ServiceException($"依赖权限存在重复按钮配置：{code}");
            }
            expanded.Add(hits[0]);
            Log.AutoExpandDependency(logger, roleId, domain, code, sources[0], sources.Length);
        }

        return expanded.Distinct().ToArray();
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "角色授权自动补齐只读依赖：roleId={RoleId} domain={Domain} added={Permission} source={Source} sourceCount={SourceCount}")]
        public static partial void AutoExpandDependency(ILogger logger, long roleId, string domain, string permission,
            string source, int sourceCount);
    }
}

/// <summary>
/// 修改角色数据权限 Handler：内置保护 → 数据范围 → 强 CAS（版本回传）→
/// 数据范围/树联动 → 重建自定义部门范围（仅在"自定义"档保留部门集合）→ 刷新在线会话。
/// </summary>
public sealed class UpdateSysRoleDataScopeCommandHandler(ISysRoleRepository repository,
    ICurrentUser currentUser, IUserSessionManager sessionManager)
    : ICommandHandler<UpdateSysRoleDataScopeCommand, int>
{
    public async ValueTask<int> Handle(UpdateSysRoleDataScopeCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.RoleId is not { } roleId)
        {
            throw new ServiceException("角色主键不能为空");
        }

        await SysRoleGuards.EnsureAllowedAsync(repository, roleId, roleKey: null, loadExisting: true, ct: cancellationToken);
        await SysRoleGuards.EnsureDataScopeAsync(repository, currentUser, [roleId], cancellationToken);

        // 自定义数据权限必须至少选择一个部门：空集合会生成恒假谓词，表现为"保存成功但看不到任何数据"
        if (string.Equals(body.DataScope, "2", StringComparison.Ordinal) && (body.DeptIds ?? []).Length == 0)
        {
            throw new ServiceException("自定义数据权限至少选择一个部门");
        }

        var entity = await repository.GetAsync(roleId, cancellationToken)
                     ?? throw new ServiceException($"修改角色'{body.RoleName}'数据权限失败，请联系管理员");
        entity.MarkExpectedVersion(body.Version);
        entity.UpdateDataScopeSettings(body.DataScope, body.DeptCheckStrictly);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        // 非"自定义"档位的部门集合无意义，服务端统一清空（不依赖前端是否正确提交）
        var deptIds = string.Equals(entity.DataScope, "2", StringComparison.Ordinal) ? body.DeptIds ?? [] : [];
        await repository.ReplaceDeptScopesAsync(roleId, deptIds, cancellationToken);
        await sessionManager.RefreshByRoleAsync(roleId, cancellationToken);
        return entity.Version ?? 0;
    }
}

/// <summary>修改角色状态 Handler（对应源 updateRoleStatus；已分配禁止停用）</summary>
public sealed class ChangeSysRoleStatusCommandHandler(ISysRoleRepository repository, ISysUserReader userReader,
    ICurrentUser currentUser)
    : ICommandHandler<ChangeSysRoleStatusCommand, object?>
{
    public async ValueTask<object?> Handle(ChangeSysRoleStatusCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.RoleId is not { } roleId)
        {
            throw new ServiceException("角色主键不能为空");
        }

        await SysRoleGuards.EnsureAllowedAsync(repository, body, loadExisting: true, cancellationToken);
        await SysRoleGuards.EnsureDataScopeAsync(repository, currentUser, [roleId], cancellationToken);

        if (body.Status == SystemConstants.Disable && await userReader.CountByRoleAsync(roleId, cancellationToken) > 0)
        {
            throw new ServiceException("角色已分配，不能禁用!");
        }

        var entity = await repository.GetAsync(roleId, cancellationToken)
                     ?? throw new ServiceException($"修改角色'{body.RoleName}'状态失败，请联系管理员");
        entity.ChangeStatus(body.Status);

        // 行内操作弱 CAS——以加载时版本为期望，仅防并发窗口丢更新
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>取消授权用户（对应源 PUT /system/role/authUser/cancel）</summary>
public sealed record CancelSysUserAuthCommand(long UserId, long RoleId) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量取消授权用户（对应源 PUT /system/role/authUser/cancelAll）</summary>
public sealed record CancelAllSysUserAuthCommand(long RoleId, long[] UserIds) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量选择用户授权（对应源 PUT /system/role/authUser/selectAll）</summary>
public sealed record SelectAllSysUserAuthCommand(long RoleId, long[] UserIds) : ICommand<object?>, ITransactionalCommand;

/// <summary>取消授权单个用户 Handler（源 deleteAuthUser：不允许修改当前用户角色 + 角色与目标用户数据范围校验）</summary>
public sealed class CancelSysUserAuthCommandHandler(ISysRoleRepository roleRepository, ISysUserRepository userRepository,
    ICurrentUser currentUser, IUserSessionManager sessionManager)
    : ICommandHandler<CancelSysUserAuthCommand, object?>
{
    public async ValueTask<object?> Handle(CancelSysUserAuthCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId == command.UserId)
        {
            throw new ServiceException("不允许修改当前用户角色!");
        }

        await SysRoleGuards.EnsureAuthOperableAsync(roleRepository, userRepository, currentUser,
            command.RoleId, [command.UserId], cancellationToken);
        await userRepository.RemoveRolesAsync([command.UserId], [command.RoleId], cancellationToken);
        await sessionManager.RefreshByUserAsync(command.UserId, cancellationToken);
        return null;
    }
}

/// <summary>批量取消授权 Handler（源 deleteAuthUsers + 角色与目标用户数据范围校验）</summary>
public sealed class CancelAllSysUserAuthCommandHandler(ISysRoleRepository roleRepository, ISysUserRepository userRepository,
    ICurrentUser currentUser, IUserSessionManager sessionManager)
    : ICommandHandler<CancelAllSysUserAuthCommand, object?>
{
    public async ValueTask<object?> Handle(CancelAllSysUserAuthCommand command, CancellationToken cancellationToken)
    {
        if (command.UserIds.Length == 0)
        {
            return null;
        }
        if (currentUser.UserId is { } currentId && command.UserIds.Contains(currentId))
        {
            throw new ServiceException("不允许修改当前用户角色!");
        }

        await SysRoleGuards.EnsureAuthOperableAsync(roleRepository, userRepository, currentUser,
            command.RoleId, command.UserIds, cancellationToken);
        await userRepository.RemoveRolesAsync(command.UserIds, [command.RoleId], cancellationToken);
        foreach (var userId in command.UserIds.Distinct())
        {
            await sessionManager.RefreshByUserAsync(userId, cancellationToken);
        }
        return null;
    }
}

/// <summary>批量选择用户授权 Handler（源 insertAuthUsers：角色与目标用户数据范围校验在本 Handler 内完成）</summary>
public sealed class SelectAllSysUserAuthCommandHandler(ISysRoleRepository roleRepository, ISysUserRepository userRepository,
    ICurrentUser currentUser, IUserSessionManager sessionManager)
    : ICommandHandler<SelectAllSysUserAuthCommand, object?>
{
    public async ValueTask<object?> Handle(SelectAllSysUserAuthCommand command, CancellationToken cancellationToken)
    {
        if (command.UserIds.Length == 0)
        {
            return null;
        }
        if (currentUser.UserId is { } currentId && command.UserIds.Contains(currentId))
        {
            throw new ServiceException("不允许修改当前用户角色!");
        }

        await SysRoleGuards.EnsureAuthOperableAsync(roleRepository, userRepository, currentUser,
            command.RoleId, command.UserIds, cancellationToken);

        // 先移除旧绑定再插入，保持"授权结果=提交集合"的幂等语义
        await userRepository.RemoveRolesAsync(command.UserIds, [command.RoleId], cancellationToken);
        foreach (var userId in command.UserIds.Distinct())
        {
            await userRepository.AddRolesAsync(userId, [command.RoleId], cancellationToken);
            await sessionManager.RefreshByUserAsync(userId, cancellationToken);
        }
        return null;
    }
}

/// <summary>
/// 删除角色 Handler（对应源 deleteRoleByIds）：
/// 数据范围（越权即拒绝）→ 逐项内置/已分配校验 → 清理菜单与部门授权 → 逻辑删除。
/// </summary>
public sealed class DeleteSysRoleCommandHandler(ISysRoleRepository repository, ISysUserReader userReader,
    ICurrentUser currentUser)
    : ICommandHandler<DeleteSysRoleCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysRoleCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        await SysRoleGuards.EnsureDataScopeAsync(repository, currentUser, command.Ids, cancellationToken);

        var roles = await repository.GetByIdsAsync(command.Ids, cancellationToken);
        foreach (var role in roles)
        {
            if (role.IsSuperAdmin)
            {
                throw new ServiceException("不允许操作超级管理员角色");
            }
            if (await userReader.CountByRoleAsync(role.RoleId, cancellationToken) > 0)
            {
                throw new ServiceException($"{role.RoleName}已分配，不能删除!");
            }
        }

        await repository.DeleteLinksAsync(command.Ids, cancellationToken);
        await repository.DeleteAsync(command.Ids, cancellationToken);
        return null;
    }
}
