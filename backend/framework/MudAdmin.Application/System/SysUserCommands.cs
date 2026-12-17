using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>新增用户（部门数据范围 + 账号/手机/邮箱唯一 + 角色岗位关联）</summary>
public sealed record AddSysUserCommand(SysUserBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改用户（内置用户保护 + 数据范围 + 唯一 + 关联重建）</summary>
public sealed record UpdateSysUserCommand(SysUserBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除用户（不能删除自己/超管/越权数据）</summary>
public sealed record DeleteSysUserCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>重置用户密码</summary>
public sealed record ResetSysUserPwdCommand(SysUserBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改用户状态</summary>
public sealed record ChangeSysUserStatusCommand(SysUserBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>用户授权角色（整体替换）</summary>
public sealed record InsertSysUserAuthCommand(long UserId, long[] RoleIds) : ICommand<object?>, ITransactionalCommand;

/// <summary>解锁用户（清空密码错误计数）</summary>
public sealed record UnlockSysUserCommand(long UserId) : ICommand<object?>;

/// <summary>修改个人资料</summary>
public sealed record UpdateSysUserProfileCommand(SysUserBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改个人密码</summary>
public sealed record ChangeSysUserPwdCommand(string? OldPassword, string? NewPassword) : ICommand<object?>;

/// <summary>用户用例公共守卫（内置用户保护、数据范围、角色/岗位授权范围）</summary>
internal static class SysUserGuards
{
    /// <summary>内置超级管理员用户不可编辑/删除（源 checkUserAllowed）</summary>
    public static void EnsureAllowed(long? userId)
    {
        if (userId == SystemConstants.SuperAdminUserId)
        {
            throw new ServiceException("不允许操作超级管理员用户");
        }
    }

    /// <summary>数据范围校验（源 checkUserDataScope：超管放行，否则按可见行判定）</summary>
    public static async Task EnsureDataScopeAsync(ISysUserRepository repository, ICurrentUser currentUser,
        long? userId, CancellationToken ct)
    {
        if (userId is not { } id || currentUser.IsAdmin)
        {
            return;
        }
        if (!await repository.IsVisibleAsync(id, ct))
        {
            throw new ServiceException("没有权限访问用户数据！");
        }
    }

    /// <summary>部门数据范围校验（源 deptService.checkDeptDataScope）</summary>
    public static async Task EnsureDeptDataScopeAsync(ISysDeptRepository deptRepository, ICurrentUser currentUser,
        long? deptId, CancellationToken ct)
    {
        if (deptId is not { } id || currentUser.IsAdmin)
        {
            return;
        }
        if (!await deptRepository.IsVisibleAsync(id, ct))
        {
            throw new ServiceException("没有权限访问部门数据！");
        }
    }

    /// <summary>
    /// 多部门数据范围校验：兼职任一部门不可见即拒（否则兼职成为越权通道）。
    /// </summary>
    public static async Task EnsureDeptsDataScopeAsync(ISysDeptRepository deptRepository, ICurrentUser currentUser,
        IReadOnlyCollection<long> deptIds, CancellationToken ct)
    {
        if (currentUser.IsAdmin || deptIds.Count == 0)
        {
            return;
        }
        foreach (var id in deptIds.Distinct())
        {
            if (!await deptRepository.IsVisibleAsync(id, ct))
            {
                throw new ServiceException("没有权限访问部门数据！");
            }
        }
    }

    /// <summary>
    /// 角色授权校验（源 insertUserRole）：非超管用户不可含超管角色；角色必须在当前用户数据范围内。
    /// 返回过滤后的角色集合。
    /// </summary>
    public static async Task<long[]> FilterRolesAsync(ISysRoleRepository roleRepository, long? targetUserId,
        long[]? roleIds, CancellationToken ct)
    {
        if (roleIds is not { Length: > 0 })
        {
            return [];
        }

        var roles = roleIds.Where(id => id > 0).Distinct().ToList();
        if (targetUserId != SystemConstants.SuperAdminUserId)
        {
            roles.Remove(SystemConstants.SuperAdminRoleId);
        }
        if (roles.Count == 0)
        {
            throw new ServiceException("不允许为普通用户分配超级管理员角色，请至少选择一个其他角色");
        }
        if (await roleRepository.CountVisibleAsync(roles, ct) != roles.Count)
        {
            throw new ServiceException("没有权限访问角色的数据");
        }
        return roles.ToArray();
    }

    /// <summary>
    /// 直属上级校验：存在性 + 不能是本人 + 不能形成汇报环（沿 manager_id 向上遍历，遇既有环即停）。
    /// 工作流「直属上级/逐级审批」依赖该链路，脏环会让解析器死循环。
    /// </summary>
    public static async Task EnsureManagerAsync(ISysUserRepository repository, long? targetUserId, long? managerId,
        CancellationToken ct)
    {
        if (managerId is not { } manager)
        {
            return;
        }
        if (targetUserId is { } target && manager == target)
        {
            throw new ServiceException("直属上级不能是本人");
        }
        if (await repository.GetAsync(manager, ct) is null)
        {
            throw new ServiceException("直属上级不存在");
        }
        if (targetUserId is not { } self)
        {
            return;
        }

        var seen = new HashSet<long>();
        var cursor = manager;
        while (cursor > 0 && seen.Add(cursor))
        {
            if (cursor == self)
            {
                throw new ServiceException("直属上级不能形成循环汇报关系");
            }
            cursor = await repository.GetManagerIdAsync(cursor, ct) ?? 0;
        }
    }

    /// <summary>岗位授权校验（源 insertUserPost：岗位数量须与可见数量一致）</summary>
    public static async Task<long[]> EnsurePostsAsync(ISysPostReader postReader, long[]? postIds,
        CancellationToken ct)
    {
        if (postIds is not { Length: > 0 })
        {
            return [];
        }

        var posts = postIds.Where(id => id > 0).Distinct().ToList();
        if (await postReader.CountVisibleAsync(posts, ct) != posts.Count)
        {
            throw new ServiceException("没有权限访问岗位的数据");
        }
        return posts.ToArray();
    }

    /// <summary>
    /// 解析并校验部门集合：主部门必须落在集合内；未提交 DeptIds 时退化为仅主部门。
    /// 提交兼职集合却未提交主部门视为不变量破坏，直接拒绝（防 sys_user.dept_id 悬空）。
    /// </summary>
    internal static long[] ResolveDeptIds(long? primaryDeptId, long[]? deptIds)
    {
        var ids = (deptIds ?? []).Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return primaryDeptId.HasValue ? [primaryDeptId.Value] : [];
        }
        if (primaryDeptId is null)
        {
            throw new ServiceException("提交兼职部门时必须同时提交主部门");
        }
        if (!ids.Contains(primaryDeptId.Value))
        {
            throw new ServiceException("主部门必须属于所选部门");
        }
        return ids;
    }
}

/// <summary>
/// 新增用户 Handler（校验顺序与源控制器一致：部门数据范围 → 账号 → 手机号 → 邮箱）：
/// 密码缺省回退 sys.user.initPassword（源 insertUser 语义），BCrypt 哈希后落库，随后写入岗位与角色关联。
/// </summary>
public sealed class AddSysUserCommandHandler(
    ISysUserRepository repository,
    ISysDeptRepository deptRepository,
    ISysRoleRepository roleRepository,
    ISysPostReader postReader,
    ISysConfigRepository configRepository,
    IPasswordVerifier passwordVerifier,
    ICurrentUser currentUser)
    : ICommandHandler<AddSysUserCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysUserCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var deptIds = SysUserGuards.ResolveDeptIds(body.DeptId, body.DeptIds);
        await SysUserGuards.EnsureDeptsDataScopeAsync(deptRepository, currentUser, deptIds, cancellationToken);

        if (body.UserName is not null && await repository.ExistsByUserNameAsync(body.UserName, null, cancellationToken))
        {
            throw new ServiceException($"新增用户'{body.UserName}'失败，登录账号已存在");
        }
        if (!string.IsNullOrEmpty(body.PhoneNumber) && await repository.ExistsByPhoneAsync(body.PhoneNumber!, null, cancellationToken))
        {
            throw new ServiceException($"新增用户'{body.UserName}'失败，手机号码已存在");
        }
        if (!string.IsNullOrEmpty(body.Email) && await repository.ExistsByEmailAsync(body.Email!, null, cancellationToken))
        {
            throw new ServiceException($"新增用户'{body.UserName}'失败，邮箱账号已存在");
        }

        var roles = await SysUserGuards.FilterRolesAsync(roleRepository, null, body.RoleIds, cancellationToken);
        var posts = await SysUserGuards.EnsurePostsAsync(postReader, body.PostIds, cancellationToken);
        await SysUserGuards.EnsureManagerAsync(repository, null, body.ManagerId, cancellationToken);

        // 插入前清理同名墓碑行，避免唯一索引 (user_name, del_flag) 被已删数据占用
        if (body.UserName is not null)
        {
            await repository.PurgeDeletedAsync(body.UserName, cancellationToken);
        }

        // 源 insertUser：未提交密码时回退初始密码（与导入路径行为一致）
        var password = body.Password;
        if (string.IsNullOrWhiteSpace(password))
        {
            password = await SysUserPasswordDefaults.GetInitPasswordAsync(configRepository, cancellationToken);
        }
        var passwordHash = passwordVerifier.Hash(password);
        var entity = SysUser.Create(body.UserName, body.NickName, body.DeptId, body.UserType, body.Email,
            body.PhoneNumber, body.Gender, body.Avatar, passwordHash, body.Status, body.Remark, body.ManagerId,
            body.EmployeeNo);
        await repository.AddAsync(entity, cancellationToken);

        // 部门集合唯一写入点：关联表 + 主部门冗余列在同一事务内完成
        await repository.ReplaceDeptsAsync(entity.UserId, deptIds, body.DeptId, cancellationToken);
        await repository.ReplacePostsAsync(entity.UserId, posts, cancellationToken);
        await repository.ReplaceRolesAsync(entity.UserId, roles, cancellationToken);
        return null;
    }
}

/// <summary>
/// 修改用户 Handler（源控制器顺序：内置保护 → 用户数据范围 → 部门数据范围 → 账号/手机/邮箱唯一）；
/// 关联重建在前、主表更新在后（与源 updateUser 一致），更新 0 行即报错避免"关联已改主表未改"。
/// </summary>
public sealed class UpdateSysUserCommandHandler(
    ISysUserRepository repository,
    ISysDeptRepository deptRepository,
    ISysRoleRepository roleRepository,
    ISysPostReader postReader,
    ICurrentUser currentUser,
    IUserSessionManager sessionManager,
    ITranslationCacheInvalidator translationCache)
    : ICommandHandler<UpdateSysUserCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysUserCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.UserId is not { } userId)
        {
            throw new ServiceException("用户主键不能为空");
        }

        SysUserGuards.EnsureAllowed(userId);
        await SysUserGuards.EnsureDataScopeAsync(repository, currentUser, userId, cancellationToken);
        var deptIds = SysUserGuards.ResolveDeptIds(body.DeptId, body.DeptIds);
        await SysUserGuards.EnsureDeptsDataScopeAsync(deptRepository, currentUser, deptIds, cancellationToken);

        if (body.UserName is not null && await repository.ExistsByUserNameAsync(body.UserName, userId, cancellationToken))
        {
            throw new ServiceException($"修改用户'{body.UserName}'失败，登录账号已存在");
        }
        if (!string.IsNullOrEmpty(body.PhoneNumber)
            && await repository.ExistsByPhoneAsync(body.PhoneNumber!, userId, cancellationToken))
        {
            throw new ServiceException($"修改用户'{body.UserName}'失败，手机号码已存在");
        }
        if (!string.IsNullOrEmpty(body.Email) && await repository.ExistsByEmailAsync(body.Email!, userId, cancellationToken))
        {
            throw new ServiceException($"修改用户'{body.UserName}'失败，邮箱账号已存在");
        }

        // 源 insertUserRole/insertUserPost 在集合为空时直接返回：未提交表示"不改动关联"
        if (body.RoleIds is not null)
        {
            var roles = await SysUserGuards.FilterRolesAsync(roleRepository, userId, body.RoleIds, cancellationToken);
            await repository.ReplaceRolesAsync(userId, roles, cancellationToken);
        }
        if (body.PostIds is not null)
        {
            var posts = await SysUserGuards.EnsurePostsAsync(postReader, body.PostIds, cancellationToken);
            await repository.ReplacePostsAsync(userId, posts, cancellationToken);
        }

        var entity = await repository.GetAsync(userId, cancellationToken)
                     ?? throw new ServiceException($"修改用户{body.UserName}信息失败");
        await SysUserGuards.EnsureManagerAsync(repository, userId, body.ManagerId, cancellationToken);
        // 编辑主链强 CAS——期望版本来自客户端提交，检测表单停留期间他人修改
        entity.MarkExpectedVersion(body.Version);
        entity.ChangeManager(body.ManagerId);
        entity.UpdateDetails(body.UserName, body.NickName, body.DeptId, body.UserType, body.Email,
            body.PhoneNumber, body.Gender, body.Avatar, body.Status, body.Remark, body.EmployeeNo);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        // 部门集合唯一写入点：关联表 + 主部门冗余列在同一事务内完成
        await repository.ReplaceDeptsAsync(userId, deptIds, body.DeptId, cancellationToken);
        // 部门/角色关联可能变更：即时刷新在线会话权限快照
        await sessionManager.RefreshByUserAsync(userId, cancellationToken);
        // 账号/昵称可能变更：精确失效翻译缓存（TTL 仍作兜底）
        await translationCache.InvalidateAsync(TranslationTypes.UserIdToName, userId, cancellationToken);
        await translationCache.InvalidateAsync(TranslationTypes.UserIdToNickname, userId, cancellationToken);
        return null;
    }
}

/// <summary>删除用户 Handler（源 remove + deleteUserByIds：不能删除自己，逐项内置保护与数据范围校验）</summary>
public sealed class DeleteSysUserCommandHandler(ISysUserRepository repository, ICurrentUser currentUser,
    IUserSessionManager sessionManager, ITranslationCacheInvalidator translationCache)
    : ICommandHandler<DeleteSysUserCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysUserCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }
        if (currentUser.UserId is { } currentId && command.Ids.Contains(currentId))
        {
            throw new ServiceException("当前用户不能删除");
        }

        foreach (var userId in command.Ids)
        {
            SysUserGuards.EnsureAllowed(userId);
            await SysUserGuards.EnsureDataScopeAsync(repository, currentUser, userId, cancellationToken);
        }

        await repository.DeleteLinksAsync(command.Ids, cancellationToken);
        if (await repository.DeleteAsync(command.Ids, cancellationToken) < 1)
        {
            throw new ServiceException("删除用户失败!");
        }
        foreach (var userId in command.Ids)
        {
            await sessionManager.RevokeByUserAsync(userId, cancellationToken);
        }
        // 已删除用户：清正缓存并让负缓存立即生效，列表不再反复查库
        await translationCache.InvalidateAsync(TranslationTypes.UserIdToName, command.Ids, cancellationToken);
        await translationCache.InvalidateAsync(TranslationTypes.UserIdToNickname, command.Ids, cancellationToken);
        return null;
    }
}

/// <summary>重置密码 Handler（源 resetPwd：内置保护 + 数据范围 + BCrypt 哈希）</summary>
public sealed class ResetSysUserPwdCommandHandler(
    ISysUserRepository repository,
    IPasswordVerifier passwordVerifier,
    ICurrentUser currentUser,
    IUserSessionManager sessionManager)
    : ICommandHandler<ResetSysUserPwdCommand, object?>
{
    public async ValueTask<object?> Handle(ResetSysUserPwdCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.UserId is not { } userId)
        {
            throw new ServiceException("用户主键不能为空");
        }

        SysUserGuards.EnsureAllowed(userId);
        await SysUserGuards.EnsureDataScopeAsync(repository, currentUser, userId, cancellationToken);

        var entity = await repository.GetAsync(userId, cancellationToken) ?? throw new ServiceException("用户不存在");
        entity.ResetPassword(passwordVerifier.Hash(body.Password ?? string.Empty));

        // 行内操作弱 CAS——以加载时版本为期望，仅防并发窗口丢更新
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        // 重置密码即时踢下线（源端语义）
        await sessionManager.RevokeByUserAsync(userId, cancellationToken);
        return null;
    }
}

/// <summary>修改用户状态 Handler（源 changeStatus）</summary>
public sealed class ChangeSysUserStatusCommandHandler(ISysUserRepository repository, ICurrentUser currentUser,
    IUserSessionManager sessionManager)
    : ICommandHandler<ChangeSysUserStatusCommand, object?>
{
    public async ValueTask<object?> Handle(ChangeSysUserStatusCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.UserId is not { } userId)
        {
            throw new ServiceException("用户主键不能为空");
        }

        SysUserGuards.EnsureAllowed(userId);
        await SysUserGuards.EnsureDataScopeAsync(repository, currentUser, userId, cancellationToken);

        var entity = await repository.GetAsync(userId, cancellationToken) ?? throw new ServiceException("用户不存在");
        entity.ChangeStatus(body.Status);

        // 行内操作弱 CAS——以加载时版本为期望，仅防并发窗口丢更新
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        // 停用即时收权：撤销全部在线会话
        if (body.Status == SystemConstants.Disable)
        {
            await sessionManager.RevokeByUserAsync(userId, cancellationToken);
        }
        return null;
    }
}

/// <summary>用户授权角色 Handler（源 insertUserAuth：数据范围校验后整体替换角色关联）</summary>
public sealed class InsertSysUserAuthCommandHandler(
    ISysUserRepository repository,
    ISysRoleRepository roleRepository,
    ICurrentUser currentUser,
    IUserSessionManager sessionManager)
    : ICommandHandler<InsertSysUserAuthCommand, object?>
{
    public async ValueTask<object?> Handle(InsertSysUserAuthCommand command, CancellationToken cancellationToken)
    {
        await SysUserGuards.EnsureDataScopeAsync(repository, currentUser, command.UserId, cancellationToken);
        var roles = await SysUserGuards.FilterRolesAsync(roleRepository, command.UserId, command.RoleIds, cancellationToken);
        await repository.ReplaceRolesAsync(command.UserId, roles, cancellationToken);
        await sessionManager.RefreshByUserAsync(command.UserId, cancellationToken);
        return null;
    }
}

/// <summary>
/// 解锁用户 Handler（源 unlock + W6/B8 越权收口）：
/// 内置用户保护 + 目标用户数据范围 → 清空 pwd_err_cnt:{userName} 与 pwd_err_lock:{userName}。
/// </summary>
public sealed class UnlockSysUserCommandHandler(ISysUserRepository repository, ICurrentUser currentUser,
    ICacheStore cache)
    : ICommandHandler<UnlockSysUserCommand, object?>
{
    public async ValueTask<object?> Handle(UnlockSysUserCommand command, CancellationToken cancellationToken)
    {
        SysUserGuards.EnsureAllowed(command.UserId);
        await SysUserGuards.EnsureDataScopeAsync(repository, currentUser, command.UserId, cancellationToken);

        var entity = await repository.GetAsync(command.UserId, cancellationToken) ?? throw new ServiceException("用户不存在");
        await cache.RemoveAsync(CacheConstants.PwdErrCntKey + entity.UserName, cancellationToken);
        await cache.RemoveAsync(CacheConstants.PwdErrLockKey + entity.UserName, cancellationToken);
        return null;
    }
}

/// <summary>
/// 修改个人资料 Handler（源 updateUserProfile）：
/// 仅当前登录用户；手机号/邮箱仍需唯一（源端控制器前置校验，提示语含登录账号）。
/// </summary>
public sealed class UpdateSysUserProfileCommandHandler(ISysUserRepository repository, ICurrentUser currentUser,
    IUserSessionManager sessionManager, ITranslationCacheInvalidator translationCache)
    : ICommandHandler<UpdateSysUserProfileCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysUserProfileCommand command, CancellationToken cancellationToken)
    {
        var loginUser = currentUser.LoginUser ?? throw new NotLoginException();
        var userId = loginUser.UserId ?? throw new NotLoginException();
        var body = command.Body;

        if (!string.IsNullOrEmpty(body.PhoneNumber)
            && await repository.ExistsByPhoneAsync(body.PhoneNumber!, userId, cancellationToken))
        {
            throw new ServiceException($"修改用户'{loginUser.Username}'失败，手机号码已存在");
        }
        if (!string.IsNullOrEmpty(body.Email) && await repository.ExistsByEmailAsync(body.Email!, userId, cancellationToken))
        {
            throw new ServiceException($"修改用户'{loginUser.Username}'失败，邮箱账号已存在");
        }

        var entity = await repository.GetAsync(userId, cancellationToken) ?? throw new ServiceException("用户不存在");
        entity.UpdateProfile(body.NickName, body.Avatar, body.PhoneNumber, body.Email, body.Gender);

        // 行内操作弱 CAS——以加载时版本为期望，仅防并发窗口丢更新
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        // 昵称/头像变更即时刷新在线会话，与 Update 主链行为一致
        await sessionManager.RefreshByUserAsync(userId, cancellationToken);
        // 昵称变更：精确失效翻译缓存
        await translationCache.InvalidateAsync(TranslationTypes.UserIdToNickname, userId, cancellationToken);
        return null;
    }
}

/// <summary>修改个人密码 Handler（源 updateUserPwd：旧密码校验 + 新旧不同 + BCrypt 落库）</summary>
public sealed class ChangeSysUserPwdCommandHandler(
    ISysUserRepository repository,
    IPasswordVerifier passwordVerifier,
    ICurrentUser currentUser,
    IUserSessionManager sessionManager)
    : ICommandHandler<ChangeSysUserPwdCommand, object?>
{
    public async ValueTask<object?> Handle(ChangeSysUserPwdCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException();
        var entity = await repository.GetAsync(userId, cancellationToken) ?? throw new ServiceException("用户不存在");

        // 公网演示站点共享账号密码由运维在重建/分发时设定，禁止自助改密，避免共享凭据失控
        if (userId == SystemConstants.DemoAccountUserId)
        {
            throw new ServiceException("演示账号不支持自助修改密码");
        }

        if (!passwordVerifier.Verify(entity.Password!, command.OldPassword ?? string.Empty))
        {
            throw new ServiceException("修改密码失败，旧密码错误");
        }
        if (passwordVerifier.Verify(entity.Password!, command.NewPassword ?? string.Empty))
        {
            throw new ServiceException("新密码不能与旧密码相同");
        }

        entity.ResetPassword(passwordVerifier.Hash(command.NewPassword ?? string.Empty));
        // 行内操作弱 CAS——以加载时版本为期望，仅防并发窗口丢更新
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        // 改密即时踢下线，要求重新登录
        await sessionManager.RevokeByUserAsync(userId, cancellationToken);
        return null;
    }
}
