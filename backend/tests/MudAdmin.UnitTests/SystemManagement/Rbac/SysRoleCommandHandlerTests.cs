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

namespace MudAdmin.UnitTests.SystemManagement.Rbac;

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
