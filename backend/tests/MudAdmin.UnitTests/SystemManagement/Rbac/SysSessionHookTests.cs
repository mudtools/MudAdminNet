using Microsoft.Extensions.Logging;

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
        menuReader.GetMenuPermsAsync(SysMenuDomains.Admin, Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>()).Returns([]);
        var sessionManager = Substitute.For<IUserSessionManager>();

        var handler = new UpdateSysRoleMenusCommandHandler(repository, menuReader, Admin(), sessionManager,
            Substitute.For<ILogger<UpdateSysRoleMenusCommandHandler>>());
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
            Substitute.For<IUserSessionManager>(),
            Substitute.For<ILogger<UpdateSysRoleMenusCommandHandler>>());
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
    public async Task 按域重建菜单授权应补齐只读依赖按钮并落库()
    {
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);
        role.RoleId = 9;
        role.Version = 1;
        var repository = Substitute.For<ISysRoleRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(role);
        repository.UpdateAsync(Arg.Any<SysRole>(), Arg.Any<CancellationToken>()).Returns(true);
        var menuReader = Substitute.For<ISysMenuReader>();
        menuReader.CountInDomainAsync(SysMenuDomains.Admin, Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>()).Returns(1);
        menuReader.GetMenuPermsAsync(SysMenuDomains.Admin, Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>()).Returns(["system:role:edit"]);
        menuReader.GetMenuIdsByPermsAsync(SysMenuDomains.Admin,
                Arg.Is<IReadOnlyCollection<string>>(perms => perms.Contains("system:role:query")),
                Arg.Any<CancellationToken>())
            .Returns([77L]);

        var handler = new UpdateSysRoleMenusCommandHandler(repository, menuReader, Admin(),
            Substitute.For<IUserSessionManager>(),
            Substitute.For<ILogger<UpdateSysRoleMenusCommandHandler>>());
        await handler.Handle(new UpdateSysRoleMenusCommand(new SysRoleMenusBo
        {
            Version = 1,
            RoleId = 9,
            RoleName = "普通角色",
            Domain = SysMenuDomains.Admin,
            MenuIds = [10]
        }), CancellationToken.None);

        await repository.Received(1).ReplaceMenusAsync(9, SysMenuDomains.Admin,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 2 && ids.Contains(10L) && ids.Contains(77L)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 依赖目标缺少按钮配置时应拒绝保存()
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
        menuReader.GetMenuPermsAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>()).Returns(["system:role:edit"]);
        menuReader.GetMenuIdsByPermsAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(),
            Arg.Any<CancellationToken>()).Returns([]);

        var handler = new UpdateSysRoleMenusCommandHandler(repository, menuReader, Admin(),
            Substitute.For<IUserSessionManager>(),
            Substitute.For<ILogger<UpdateSysRoleMenusCommandHandler>>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysRoleMenusCommand(new SysRoleMenusBo
            {
                Version = 1,
                RoleId = 9,
                RoleName = "普通角色",
                Domain = SysMenuDomains.Admin,
                MenuIds = [10]
            }), CancellationToken.None));

        Assert.Equal("依赖权限缺少按钮配置：system:role:query", ex.Message);
        await repository.DidNotReceive().ReplaceMenusAsync(Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 自定义数据权限空部门应拒绝()
    {
        var repository = Substitute.For<ISysRoleRepository>();

        var handler = new UpdateSysRoleDataScopeCommandHandler(repository, Admin(),
            Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysRoleDataScopeCommand(new SysRoleDataScopeBo
            {
                Version = 1,
                RoleId = 9,
                RoleName = "普通角色",
                DataScope = "2",
                DeptIds = []
            }), CancellationToken.None));

        Assert.Equal("自定义数据权限至少选择一个部门", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysRole>(), Arg.Any<CancellationToken>());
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
