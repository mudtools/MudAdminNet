using NSubstitute;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests;

/// <summary>角色应用层用例测试（内置角色保护、已分配禁止停用/删除、数据范围）。</summary>
public class SysRoleCommandHandlerTests
{
    private static ICurrentUser Admin()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        return user;
    }

    [Fact]
    public async Task 新增角色使用超管标识符应拒绝()
    {
        var repository = Substitute.For<ISysRoleRepository>();
        var handler = new AddSysRoleCommandHandler(repository);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysRoleCommand(new SysRoleBo
            {
                RoleName = "超管",
                RoleKey = SystemConstants.SuperAdminRoleKey,
                RoleSort = 1
            }), CancellationToken.None));

        Assert.Equal("不允许使用系统内置管理员角色标识符!", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysRole>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增角色只落基础信息不写菜单授权()
    {
        var repository = Substitute.For<ISysRoleRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), null, Arg.Any<CancellationToken>()).Returns(false);
        repository.ExistsByKeyAsync(Arg.Any<string>(), null, Arg.Any<CancellationToken>()).Returns(false);

        var handler = new AddSysRoleCommandHandler(repository);
        await handler.Handle(new AddSysRoleCommand(new SysRoleBo
        {
            RoleName = "普通角色",
            RoleKey = "common",
            RoleSort = 2
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(Arg.Is<SysRole>(r => r.RoleKey == "common"),
            Arg.Any<CancellationToken>());
        // 菜单授权改由 PUT /system/role/menus 按域完成，新增不再写关联表
        await repository.DidNotReceive().ReplaceMenusAsync(Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改角色为停用且已分配应拒绝()
    {
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);
        role.RoleId = 9;
        var repository = Substitute.For<ISysRoleRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(role);
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>()).Returns(false);
        repository.ExistsByKeyAsync(Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>()).Returns(false);
        var userReader = Substitute.For<ISysUserReader>();
        userReader.CountByRoleAsync(9L, Arg.Any<CancellationToken>()).Returns(2);

        var handler = new UpdateSysRoleCommandHandler(repository, userReader, Admin(),
            Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysRoleCommand(new SysRoleBo
            {
                RoleId = 9,
                RoleName = "普通角色",
                RoleKey = "common",
                RoleSort = 2,
                Status = SystemConstants.Disable
            }), CancellationToken.None));

        Assert.Equal("角色已分配，不能禁用!", ex.Message);
    }

    [Fact]
    public async Task 删除已分配角色应拒绝()
    {
        var repository = Substitute.For<ISysRoleRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new SysRole { RoleId = 9, RoleName = "普通角色", RoleKey = "common" }]);
        var userReader = Substitute.For<ISysUserReader>();
        userReader.CountByRoleAsync(9L, Arg.Any<CancellationToken>()).Returns(1);

        var handler = new DeleteSysRoleCommandHandler(repository, userReader, Admin());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysRoleCommand([9]), CancellationToken.None));

        Assert.Equal("普通角色已分配，不能删除!", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管修改不可见角色应拒绝()
    {
        var repository = Substitute.For<ISysRoleRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns((SysRole?)null);
        repository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(0);
        var handler = new UpdateSysRoleCommandHandler(repository, Substitute.For<ISysUserReader>(),
            NormalUser(), Substitute.For<IUserSessionManager>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysRoleCommand(new SysRoleBo
            {
                RoleId = 9,
                RoleName = "普通角色",
                RoleKey = "common"
            }), CancellationToken.None));

        Assert.Equal("没有权限访问部分角色数据！", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysRole>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管删除不可见角色应拒绝()
    {
        var repository = Substitute.For<ISysRoleRepository>();
        repository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(0);
        var handler = new DeleteSysRoleCommandHandler(repository, Substitute.For<ISysUserReader>(),
            NormalUser());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysRoleCommand([9]), CancellationToken.None));

        Assert.Equal("没有权限访问部分角色数据！", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }

    // ── authUser 系列越权收口──────────────────────

    private static ICurrentUser NormalUser(long userId = 100)
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(false);
        user.UserId.Returns(userId);
        return user;
    }

    private static SysRole VisibleRole()
        => new() { RoleId = 9, RoleName = "普通角色", RoleKey = "common" };

    private static SysRole SuperAdminRole()
        => new() { RoleId = SystemConstants.SuperAdminRoleId, RoleName = "超级管理员", RoleKey = SystemConstants.SuperAdminRoleKey };

    [Fact]
    public async Task 非超管对超管角色SelectAll应拒绝且不授权()
    {
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.GetAsync(SystemConstants.SuperAdminRoleId, Arg.Any<CancellationToken>())
            .Returns(SuperAdminRole());
        var userRepository = Substitute.For<ISysUserRepository>();

        var handler = new SelectAllSysUserAuthCommandHandler(roleRepository, userRepository,
            NormalUser(), Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SelectAllSysUserAuthCommand(SystemConstants.SuperAdminRoleId, [200]),
                CancellationToken.None));

        Assert.Equal("不允许操作超级管理员角色", ex.Message);
        await userRepository.DidNotReceive().AddRolesAsync(Arg.Any<long>(),
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管对不可见角色SelectAll应拒绝()
    {
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns((SysRole?)null);
        var userRepository = Substitute.For<ISysUserRepository>();

        var handler = new SelectAllSysUserAuthCommandHandler(roleRepository, userRepository,
            NormalUser(), Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SelectAllSysUserAuthCommand(9, [200]), CancellationToken.None));

        Assert.Equal("角色不存在或不可见", ex.Message);
    }

    [Fact]
    public async Task 非超管对不可见角色Cancel与CancelAll应拒绝()
    {
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns((SysRole?)null);
        var userRepository = Substitute.For<ISysUserRepository>();
        var currentUser = NormalUser();

        var cancelHandler = new CancelSysUserAuthCommandHandler(roleRepository, userRepository,
            currentUser, Substitute.For<IUserSessionManager>());
        var ex1 = await Assert.ThrowsAsync<ServiceException>(async () =>
            await cancelHandler.Handle(new CancelSysUserAuthCommand(200, 9), CancellationToken.None));
        Assert.Equal("角色不存在或不可见", ex1.Message);

        var cancelAllHandler = new CancelAllSysUserAuthCommandHandler(roleRepository, userRepository,
            currentUser, Substitute.For<IUserSessionManager>());
        var ex2 = await Assert.ThrowsAsync<ServiceException>(async () =>
            await cancelAllHandler.Handle(new CancelAllSysUserAuthCommand(9, [200, 201]), CancellationToken.None));
        Assert.Equal("角色不存在或不可见", ex2.Message);

        await userRepository.DidNotReceive().RemoveRolesAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管对可见角色但目标用户不可见SelectAll应拒绝()
    {
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(VisibleRole());
        roleRepository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(1);
        var userRepository = Substitute.For<ISysUserRepository>();
        userRepository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(0);

        var handler = new SelectAllSysUserAuthCommandHandler(roleRepository, userRepository,
            NormalUser(), Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SelectAllSysUserAuthCommand(9, [200, 201]), CancellationToken.None));

        Assert.Equal("没有权限访问用户数据", ex.Message);
        await userRepository.DidNotReceive().AddRolesAsync(Arg.Any<long>(),
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 超管对可见角色与可见用户SelectAll应放行并刷新会话()
    {
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(VisibleRole());
        var userRepository = Substitute.For<ISysUserRepository>();
        var sessionManager = Substitute.For<IUserSessionManager>();

        var handler = new SelectAllSysUserAuthCommandHandler(roleRepository, userRepository,
            Admin(), sessionManager);
        await handler.Handle(new SelectAllSysUserAuthCommand(9, [200, 201]), CancellationToken.None);

        await userRepository.Received(2).AddRolesAsync(Arg.Any<long>(),
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Contains(9L)), Arg.Any<CancellationToken>());
        await sessionManager.Received(2).RefreshByUserAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task authUser操作自己应仍拒绝()
    {
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(VisibleRole());
        var userRepository = Substitute.For<ISysUserRepository>();
        var currentUser = NormalUser(userId: 200);

        var handler = new SelectAllSysUserAuthCommandHandler(roleRepository, userRepository,
            currentUser, Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SelectAllSysUserAuthCommand(9, [200]), CancellationToken.None));

        Assert.Equal("不允许修改当前用户角色!", ex.Message);
    }
}

/// <summary>用户应用层用例测试（超管保护、唯一性、密码哈希、角色授权过滤）。</summary>
public class SysUserCommandHandlerTests
{
    private static ICurrentUser Admin(long? userId = 1)
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        user.UserId.Returns(userId);
        return user;
    }

    private static ICurrentUser NormalUser(long userId = 100)
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(false);
        user.UserId.Returns(userId);
        return user;
    }

    private static IPasswordVerifier Hasher()
    {
        var verifier = Substitute.For<IPasswordVerifier>();
        verifier.Hash(Arg.Any<string>()).Returns("$2a$10$hashed");
        return verifier;
    }

    [Fact]
    public async Task 新增用户手机号重复应报错()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.ExistsByUserNameAsync(Arg.Any<string>(), null, Arg.Any<CancellationToken>()).Returns(false);
        repository.ExistsByPhoneAsync("13800000000", null, Arg.Any<CancellationToken>()).Returns(true);
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(1);
        var postReader = Substitute.For<ISysPostReader>();
        var deptRepository = Substitute.For<ISysDeptRepository>();

        var handler = new AddSysUserCommandHandler(repository, deptRepository, roleRepository, postReader,
            Substitute.For<ISysConfigRepository>(), Hasher(), Admin());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysUserCommand(new SysUserBo
            {
                UserName = "zhangsan",
                NickName = "张三",
                PhoneNumber = "13800000000",
                Password = "Passw0rd!",
                RoleIds = [2]
            }), CancellationToken.None));

        Assert.Equal("新增用户'zhangsan'失败，手机号码已存在", ex.Message);
    }

    [Fact]
    public async Task 新增用户应按哈希落库并写入角色岗位()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.ExistsByUserNameAsync(Arg.Any<string>(), null, Arg.Any<CancellationToken>()).Returns(false);
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(1);
        var postReader = Substitute.For<ISysPostReader>();
        postReader.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>()).Returns(1);

        var handler = new AddSysUserCommandHandler(repository, Substitute.For<ISysDeptRepository>(), roleRepository,
            postReader, Substitute.For<ISysConfigRepository>(), Hasher(), Admin());
        await handler.Handle(new AddSysUserCommand(new SysUserBo
        {
            UserName = "zhangsan",
            NickName = "张三",
            Password = "Passw0rd!",
            RoleIds = [2],
            PostIds = [3]
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(
            Arg.Is<SysUser>(u => u.UserName == "zhangsan" && u.Password == "$2a$10$hashed"),
            Arg.Any<CancellationToken>());
        await repository.Received(1).ReplaceRolesAsync(Arg.Any<long>(),
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Contains(2L)), Arg.Any<CancellationToken>());
        await repository.Received(1).ReplacePostsAsync(Arg.Any<long>(),
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Contains(3L)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改超管用户应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        var handler = new UpdateSysUserCommandHandler(repository, Substitute.For<ISysDeptRepository>(),
            Substitute.For<ISysRoleRepository>(), Substitute.For<ISysPostReader>(), Admin(),
            Substitute.For<IUserSessionManager>(), Substitute.For<ITranslationCacheInvalidator>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysUserCommand(new SysUserBo
            {
                UserId = SystemConstants.SuperAdminUserId,
                UserName = "admin",
                NickName = "超级管理员",
                RoleIds = [2]
            }), CancellationToken.None));

        Assert.Equal("不允许操作超级管理员用户", ex.Message);
    }

    [Fact]
    public async Task 删除当前用户应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        var handler = new DeleteSysUserCommandHandler(repository, Admin(userId: 9),
            Substitute.For<IUserSessionManager>(), Substitute.For<ITranslationCacheInvalidator>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysUserCommand([9]), CancellationToken.None));

        Assert.Equal("当前用户不能删除", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管修改不可见用户应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.IsVisibleAsync(200L, Arg.Any<CancellationToken>()).Returns(false);
        var handler = new UpdateSysUserCommandHandler(repository, Substitute.For<ISysDeptRepository>(),
            Substitute.For<ISysRoleRepository>(), Substitute.For<ISysPostReader>(), NormalUser(),
            Substitute.For<IUserSessionManager>(), Substitute.For<ITranslationCacheInvalidator>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysUserCommand(new SysUserBo
            {
                UserId = 200,
                UserName = "other"
            }), CancellationToken.None));

        Assert.Equal("没有权限访问用户数据！", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管删除不可见用户应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.IsVisibleAsync(200L, Arg.Any<CancellationToken>()).Returns(false);
        var handler = new DeleteSysUserCommandHandler(repository, NormalUser(),
            Substitute.For<IUserSessionManager>(), Substitute.For<ITranslationCacheInvalidator>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysUserCommand([200]), CancellationToken.None));

        Assert.Equal("没有权限访问用户数据！", ex.Message);
        await repository.DidNotReceive().DeleteLinksAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 授权角色应剔除超管角色()
    {
        var repository = Substitute.For<ISysUserRepository>();
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(1);

        var sessionManager = Substitute.For<IUserSessionManager>();
        var handler = new InsertSysUserAuthCommandHandler(repository, roleRepository, Admin(), sessionManager);
        await handler.Handle(new InsertSysUserAuthCommand(5,
            [SystemConstants.SuperAdminRoleId, 2]), CancellationToken.None);

        await repository.Received(1).ReplaceRolesAsync(5,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 1 && ids.Contains(2L)),
            Arg.Any<CancellationToken>());
        await sessionManager.Received(1).RefreshByUserAsync(5, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 授权仅超管角色应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        var roleRepository = Substitute.For<ISysRoleRepository>();

        var handler = new InsertSysUserAuthCommandHandler(repository, roleRepository, Admin(),
            Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new InsertSysUserAuthCommand(5, [SystemConstants.SuperAdminRoleId]),
                CancellationToken.None));

        Assert.Equal("不允许为普通用户分配超级管理员角色，请至少选择一个其他角色", ex.Message);
    }

    [Fact]
    public async Task 修改密码旧密码错误应拒绝()
    {
        var user = SysUser.Create("zhangsan", "张三", null, "sys_user", null, null, "0", null, "old-hash",
            SystemConstants.Normal, null);
        user.UserId = 5;
        var repository = Substitute.For<ISysUserRepository>();
        repository.GetAsync(5L, Arg.Any<CancellationToken>()).Returns(user);

        var verifier = Substitute.For<IPasswordVerifier>();
        verifier.Verify("old-hash", "wrong").Returns(false);

        var handler = new ChangeSysUserPwdCommandHandler(repository, verifier, Admin(userId: 5),
            Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new ChangeSysUserPwdCommand("wrong", "NewPassw0rd!"), CancellationToken.None));

        Assert.Equal("修改密码失败，旧密码错误", ex.Message);
    }

    // ── 密码链路补强（W2/A2）──────────────────────────────

    [Fact]
    public async Task 新增用户不传密码应回退初始密码哈希落库()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.ExistsByUserNameAsync(Arg.Any<string>(), null, Arg.Any<CancellationToken>()).Returns(false);
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(1);
        var configRepository = Substitute.For<ISysConfigRepository>();
        configRepository.GetByKeyAsync("sys.user.initPassword", Arg.Any<CancellationToken>())
            .Returns(new SysConfig { ConfigKey = "sys.user.initPassword", ConfigValue = "Init@12345" });
        var verifier = Substitute.For<IPasswordVerifier>();
        verifier.Hash("Init@12345").Returns("$2a$10$init-hash");

        var handler = new AddSysUserCommandHandler(repository, Substitute.For<ISysDeptRepository>(), roleRepository,
            Substitute.For<ISysPostReader>(), configRepository, verifier, Admin());
        await handler.Handle(new AddSysUserCommand(new SysUserBo
        {
            UserName = "lisi",
            NickName = "李四",
            RoleIds = [2]
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(
            Arg.Is<SysUser>(u => u.UserName == "lisi" && u.Password == "$2a$10$init-hash"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增用户密码为空串应被Validator拒绝()
    {
        var validator = new AddSysUserCommandValidator();
        var result = await validator.ValidateAsync(new AddSysUserCommand(new SysUserBo
        {
            UserName = "zhangsan",
            NickName = "张三",
            Password = ""
        }), CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Contains("密码长度必须在5到20个字符之间", result.Errors.Select(e => e.ErrorMessage));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0123456789012345678901")]
    public async Task 重置密码为空或越界应被Validator拒绝(string password)
    {
        var validator = new ResetSysUserPwdCommandValidator();
        var result = await validator.ValidateAsync(new ResetSysUserPwdCommand(new SysUserBo
        {
            UserId = 5,
            Password = password
        }), CancellationToken.None);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0123456789012345678901")]
    public async Task 修改个人密码为空或越界应被Validator拒绝(string newPassword)
    {
        var validator = new ChangeSysUserPwdCommandValidator();
        var result = await validator.ValidateAsync(
            new ChangeSysUserPwdCommand("OldPassw0rd!", newPassword), CancellationToken.None);

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task 重置密码合法长度应通过Validator()
    {
        var validator = new ResetSysUserPwdCommandValidator();
        var result = await validator.ValidateAsync(new ResetSysUserPwdCommand(new SysUserBo
        {
            UserId = 5,
            Password = "Passw0rd!"
        }), CancellationToken.None);

        Assert.True(result.IsValid);
    }
}

/// <summary>菜单领域规则与路由构建测试（对应源 SysMenu 派生属性 + buildMenus）。</summary>
public class SysMenuDomainTests
{
    [Fact]
    public void 级目录路由应补斜杠且使用Layout组件()
    {
        var menu = SysMenu.Create("系统管理", SystemConstants.TopParentId, 1, SystemConstants.TypeDir, "system",
            null, null, SystemConstants.No, SystemConstants.Yes, "0", SystemConstants.Normal, null, "system", null,
            null, null);
        menu.MenuId = 100;

        Assert.Equal("System", menu.RouteName);
        Assert.Equal("/system", menu.RouterPath);
        Assert.Equal(SystemConstants.Layout, menu.ComponentInfo);
    }

    [Fact]
    public void 一级菜单应为内部跳转()
    {
        var menu = SysMenu.Create("用户管理", SystemConstants.TopParentId, 1, SystemConstants.TypeMenu, "user",
            "system/user/index", null, SystemConstants.No, SystemConstants.Yes, "0", SystemConstants.Normal,
            "system:user:list", "user", null, null, null);
        menu.MenuId = 101;

        Assert.True(menu.IsMenuFrame);
        Assert.Equal(string.Empty, menu.RouteName);
        Assert.Equal("/", menu.RouterPath);
        // 源 getComponentInfo：一级菜单内部跳转外层固定 Layout，页面组件下放到 children
        Assert.Equal(SystemConstants.Layout, menu.ComponentInfo);

        var routers = SysMenuPresentation.BuildRouters([menu]);
        var root = Assert.Single(routers);
        Assert.Null(root.Meta);
        var child = Assert.Single(root.Children!);
        Assert.Equal("User101", child.Name);
    }

    [Fact]
    public void 路由祖先闭包应补齐目录且不重复()
    {
        var parentById = new Dictionary<long, long> { [3] = 2, [2] = 1, [1] = 0 };
        var containers = new HashSet<long> { 1, 2 };

        var expanded = SysMenuPresentation.ExpandWithAncestors([3, 2], parentById, containers);

        Assert.Equal(new long[] { 3, 2, 1 }, expanded);
        Assert.Equal(expanded.Count, expanded.Distinct().Count());
    }

    [Fact]
    public void 路由祖先闭包遇到断链或非目录应停止()
    {
        var parentById = new Dictionary<long, long> { [3] = 2, [2] = 99 };
        var containers = new HashSet<long> { 2 };

        var expanded = SysMenuPresentation.ExpandWithAncestors([3], parentById, containers);

        Assert.Equal(new long[] { 3, 2 }, expanded);
    }

    [Fact]
    public void 路由祖先闭包应限制深度()
    {
        var parentById = Enumerable.Range(1, 40).ToDictionary(id => (long)id, id => (long)id - 1);
        var containers = Enumerable.Range(1, 40).Select(id => (long)id).ToHashSet();

        var expanded = SysMenuPresentation.ExpandWithAncestors([40], parentById, containers, maxDepth: 3);

        Assert.Equal(new long[] { 40, 39, 38, 37 }, expanded);
    }

    [Fact]
    public void 内链地址应替换域名特殊字符()
    {
        Assert.Equal("mudadmin/vip/", SysMenu.InnerLinkReplaceEach("http://www.mudadmin.vip/"));
        Assert.True(SysMenu.IsHttp("https://mudadmin.vip"));
        Assert.False(SysMenu.IsHttp("system/user"));
    }

    [Fact]
    public void 菜单名称必填且限长()
    {
        Assert.Throws<DomainException>(() => SysMenu.Create(null, 0, 1, SystemConstants.TypeDir, null, null,
            null, null, null, null, null, null, null, null, null, null));

        var tooLong = new string('菜', SysMenu.MaxMenuNameLength + 1);
        Assert.Throws<DomainException>(() => SysMenu.Create(tooLong, 0, 1, SystemConstants.TypeDir, null, null,
            null, null, null, null, null, null, null, null, null, null));
    }

    [Fact]
    public async Task 新增菜单路由冲突应拒绝()
    {
        var repository = Substitute.For<ISysMenuRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        var reader = Substitute.For<ISysMenuReader>();
        reader.GetRouteCandidatesAsync(Arg.Any<CancellationToken>())
            .Returns([new SysMenuRouteCandidate(9, 0, "system", SystemConstants.TypeDir, SystemConstants.No, "系统管理")]);

        var handler = new AddSysMenuCommandHandler(repository, reader,
            Substitute.For<ISysBusinessAppRepository>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysMenuCommand(new SysMenuBo
            {
                ParentId = 0,
                MenuName = "系统管理2",
                MenuType = SystemConstants.TypeDir,
                Path = "system",
                OrderNum = 2
            }), CancellationToken.None));

        Assert.Equal("新增菜单'系统管理2'失败，路由名称或地址已存在", ex.Message);
    }

    [Fact]
    public async Task 新增外链菜单地址非法应拒绝()
    {
        var repository = Substitute.For<ISysMenuRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        var reader = Substitute.For<ISysMenuReader>();

        var handler = new AddSysMenuCommandHandler(repository, reader,
            Substitute.For<ISysBusinessAppRepository>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysMenuCommand(new SysMenuBo
            {
                ParentId = 0,
                MenuName = "外链",
                MenuType = SystemConstants.TypeMenu,
                Path = "mudadmin.vip",
                IsFrame = SystemConstants.Yes,
                OrderNum = 3
            }), CancellationToken.None));

        Assert.Equal("新增菜单'外链'失败，地址必须以http(s)://开头", ex.Message);
    }

    [Fact]
    public async Task 删除存在子菜单应返回警告码()
    {
        var repository = Substitute.For<ISysMenuRepository>();
        var reader = Substitute.For<ISysMenuReader>();
        reader.CountChildrenAsync(100L, Arg.Any<CancellationToken>()).Returns(1);

        var handler = new DeleteSysMenuCommandHandler(repository, reader,
            Substitute.For<ISysBusinessAppRepository>());
        var ex = await Assert.ThrowsAsync<ServiceWarnException>(async () =>
            await handler.Handle(new DeleteSysMenuCommand(100), CancellationToken.None));

        Assert.Equal("存在子菜单,不允许删除", ex.Message);
        Assert.Equal(601, ex.Code);
    }
}

/// <summary>用户/角色/公告领域不变量测试。</summary>
public class SysUserRoleDomainTests
{
    [Fact]
    public void 用户账号长度应受限()
    {
        Assert.Throws<DomainException>(() => SysUser.Create("a", "张三", null, null, null, null, null, null,
            "hash", null, null));
        Assert.Throws<DomainException>(() => SysUser.Create(new string('u', 31), "张三", null, null, null, null,
            null, null, "hash", null, null));
    }

    [Fact]
    public void 用户停用与启用应幂等()
    {
        var user = SysUser.Create("zhangsan", "张三", null, null, null, null, null, null, "hash", null, null);
        user.Disable();
        user.Disable();
        Assert.True(user.IsDisabled);

        user.Enable();
        Assert.False(user.IsDisabled);
    }

    [Fact]
    public void 重置密码应拒绝空哈希()
    {
        var user = SysUser.Create("zhangsan", "张三", null, null, null, null, null, null, "hash", null, null);
        Assert.Throws<DomainException>(() => user.ResetPassword("  "));
        user.ResetPassword("new-hash");
        Assert.Equal("new-hash", user.Password);
    }

    [Fact]
    public void 角色数据范围非法应违例()
    {
        var role = SysRole.Create("普通角色", "common", 1, "1", true, true, SystemConstants.Normal, null);
        Assert.Throws<DomainException>(() => role.UpdateDataScopeSettings("9", null));

        role.UpdateDataScopeSettings("2", false);
        role.UpdateMenuSettings(false);
        Assert.Equal("2", role.DataScope);
        Assert.False(role.MenuCheckStrictly);
        Assert.False(role.DeptCheckStrictly);
    }

    [Fact]
    public void 公告标题必填且限长()
    {
        Assert.Throws<DomainException>(() => SysNotice.Create(" ", "1", null, null, null));
        var tooLong = new string('告', SysNotice.MaxNoticeTitleLength + 1);
        Assert.Throws<DomainException>(() => SysNotice.Create(tooLong, "1", null, null, null));

        var notice = SysNotice.Create("停服公告", "1", "内容", null, null);
        Assert.Equal("0", notice.Status);
    }
}

/// <summary>用户/角色写操作的在线会话联动测试（docs/需求说明-02-组织机构权限架构.md 钩子表）。</summary>
public class SysSessionHookTests
{
    private static ICurrentUser Admin(long? userId = 1)
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        user.UserId.Returns(userId);
        return user;
    }

    private static SysUser User(long userId = 5)
    {
        var user = SysUser.Create("zhangsan", "张三", null, "sys_user", null, null, "0", null, "old-hash",
            SystemConstants.Normal, null);
        user.UserId = userId;
        return user;
    }

    [Fact]
    public async Task 删除用户成功应撤销其全部会话()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>()).Returns(1);
        var sessionManager = Substitute.For<IUserSessionManager>();

        var handler = new DeleteSysUserCommandHandler(repository, Admin(userId: 9), sessionManager,
            Substitute.For<ITranslationCacheInvalidator>());
        await handler.Handle(new DeleteSysUserCommand([5]), CancellationToken.None);

        await sessionManager.Received(1).RevokeByUserAsync(5, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 重置密码成功应撤销其全部会话()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.GetAsync(5L, Arg.Any<CancellationToken>()).Returns(User());
        repository.UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>()).Returns(true);
        var verifier = Substitute.For<IPasswordVerifier>();
        verifier.Hash(Arg.Any<string>()).Returns("$2a$10$hashed");
        var sessionManager = Substitute.For<IUserSessionManager>();

        var handler = new ResetSysUserPwdCommandHandler(repository, verifier, Admin(), sessionManager);
        await handler.Handle(new ResetSysUserPwdCommand(new SysUserBo { UserId = 5, Password = "NewPassw0rd!" }),
            CancellationToken.None);

        await sessionManager.Received(1).RevokeByUserAsync(5, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 停用用户成功应撤销其全部会话()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.GetAsync(5L, Arg.Any<CancellationToken>()).Returns(User());
        repository.UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>()).Returns(true);
        var sessionManager = Substitute.For<IUserSessionManager>();

        var handler = new ChangeSysUserStatusCommandHandler(repository, Admin(), sessionManager);
        await handler.Handle(new ChangeSysUserStatusCommand(new SysUserBo
        {
            UserId = 5,
            Status = SystemConstants.Disable
        }), CancellationToken.None);

        await sessionManager.Received(1).RevokeByUserAsync(5, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 启用用户不应撤销会话()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.GetAsync(5L, Arg.Any<CancellationToken>()).Returns(User());
        repository.UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>()).Returns(true);
        var sessionManager = Substitute.For<IUserSessionManager>();

        var handler = new ChangeSysUserStatusCommandHandler(repository, Admin(), sessionManager);
        await handler.Handle(new ChangeSysUserStatusCommand(new SysUserBo
        {
            UserId = 5,
            Status = SystemConstants.Normal
        }), CancellationToken.None);

        await sessionManager.DidNotReceive().RevokeByUserAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 按域重建菜单授权成功应刷新该角色在线会话并回传新版本()
    {
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);
        role.RoleId = 9;
        role.Version = 1;
        var repository = Substitute.For<ISysRoleRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(role);
        repository.UpdateAsync(Arg.Any<SysRole>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                call.Arg<SysRole>().Version = 2;
                return true;
            });
        var menuReader = Substitute.For<ISysMenuReader>();
        menuReader.CountInDomainAsync(SysMenuDomains.Admin, Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>()).Returns(2);
        var sessionManager = Substitute.For<IUserSessionManager>();

        var handler = new UpdateSysRoleMenusCommandHandler(repository, menuReader, Admin(), sessionManager);
        var version = await handler.Handle(new UpdateSysRoleMenusCommand(new SysRoleMenusBo
        {
            Version = 1,
            RoleId = 9,
            RoleName = "普通角色",
            Domain = SysMenuDomains.Admin,
            MenuIds = [1, 2]
        }), CancellationToken.None);

        Assert.Equal(2, version);
        await repository.Received(1).ReplaceMenusAsync(9, SysMenuDomains.Admin,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 2), Arg.Any<CancellationToken>());
        await sessionManager.Received(1).RefreshByRoleAsync(9, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 按域重建菜单授权含域外或不存在菜单应拒绝()
    {
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);
        role.RoleId = 9;
        role.Version = 1;
        var repository = Substitute.For<ISysRoleRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(role);
        repository.UpdateAsync(Arg.Any<SysRole>(), Arg.Any<CancellationToken>()).Returns(true);
        var menuReader = Substitute.For<ISysMenuReader>();
        menuReader.CountInDomainAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>()).Returns(1);

        var handler = new UpdateSysRoleMenusCommandHandler(repository, menuReader, Admin(),
            Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysRoleMenusCommand(new SysRoleMenusBo
            {
                Version = 1,
                RoleId = 9,
                RoleName = "普通角色",
                Domain = SysMenuDomains.Admin,
                MenuIds = [1, 999]
            }), CancellationToken.None));

        Assert.Equal("包含不存在、已删除或不属于该域的菜单", ex.Message);
        await repository.DidNotReceive().ReplaceMenusAsync(Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 数据权限非自定义档位应清空部门集合()
    {
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);
        role.RoleId = 9;
        role.Version = 1;
        var repository = Substitute.For<ISysRoleRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(role);
        repository.UpdateAsync(Arg.Any<SysRole>(), Arg.Any<CancellationToken>()).Returns(true);

        var handler = new UpdateSysRoleDataScopeCommandHandler(repository, Admin(),
            Substitute.For<IUserSessionManager>());
        await handler.Handle(new UpdateSysRoleDataScopeCommand(new SysRoleDataScopeBo
        {
            Version = 1,
            RoleId = 9,
            RoleName = "普通角色",
            DataScope = "5",
            DeptIds = [10, 11]
        }), CancellationToken.None);

        await repository.Received(1).ReplaceDeptScopesAsync(9,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 0), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改个人密码成功应撤销本人会话()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.GetAsync(5L, Arg.Any<CancellationToken>()).Returns(User());
        repository.UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>()).Returns(true);
        var verifier = Substitute.For<IPasswordVerifier>();
        verifier.Verify("old-hash", "OldPassw0rd!").Returns(true);
        verifier.Verify("old-hash", "NewPassw0rd!").Returns(false);
        verifier.Hash(Arg.Any<string>()).Returns("$2a$10$hashed");
        var sessionManager = Substitute.For<IUserSessionManager>();

        var handler = new ChangeSysUserPwdCommandHandler(repository, verifier, Admin(userId: 5), sessionManager);
        await handler.Handle(new ChangeSysUserPwdCommand("OldPassw0rd!", "NewPassw0rd!"), CancellationToken.None);

        await sessionManager.Received(1).RevokeByUserAsync(5, Arg.Any<CancellationToken>());
    }
}
/// <summary>状态归一化领域测试（W9-C1：非法状态值显式拒绝，杜绝"传任意值静默启用"）。</summary>
public class SysStatusNormalizationTests
{
    [Fact]
    public void 角色非法状态值应抛领域异常()
    {
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);

        Assert.Throws<DomainException>(() => role.ChangeStatus("abc"));
    }

    [Fact]
    public void 用户非法状态值应抛领域异常()
    {
        var user = SysUser.Create("zhangsan", "张三", null, "sys_user", null, null, "0", null, "hash",
            SystemConstants.Normal, null);

        Assert.Throws<DomainException>(() => user.ChangeStatus("abc"));
    }

    [Theory]
    [InlineData(SystemConstants.Normal)]
    [InlineData(SystemConstants.Disable)]
    public void 合法状态值应正常流转(string status)
    {
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);
        role.ChangeStatus(status);
        Assert.Equal(status, role.Status);

        var user = SysUser.Create("zhangsan", "张三", null, "sys_user", null, null, "0", null, "hash",
            SystemConstants.Normal, null);
        user.ChangeStatus(status);
        Assert.Equal(status, user.Status);
    }
}
