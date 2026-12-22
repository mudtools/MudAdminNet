using NSubstitute;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Rbac;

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
            Substitute.For<ISysConfigRepository>(), Hasher());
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
            postReader, Substitute.For<ISysConfigRepository>(), Hasher());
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

    // 停用部门不可作为用户归属：可见性 + 状态合并为一次判定

    [Fact]
    public async Task 新增用户归属停用部门应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.ExistsByUserNameAsync(Arg.Any<string>(), null, Arg.Any<CancellationToken>()).Returns(false);
        var deptRepository = Substitute.For<ISysDeptRepository>();
        deptRepository.IsUsableAsync(100L, Arg.Any<CancellationToken>()).Returns(false);

        var handler = new AddSysUserCommandHandler(repository, deptRepository,
            Substitute.For<ISysRoleRepository>(), Substitute.For<ISysPostReader>(),
            Substitute.For<ISysConfigRepository>(), Hasher());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysUserCommand(new SysUserBo
            {
                UserName = "zhangsan",
                NickName = "张三",
                DeptId = 100,
                Password = "Passw0rd!",
                RoleIds = [2]
            }), CancellationToken.None));

        Assert.Equal("部门停用，不允许选择", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增用户归属正常部门应放行()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.ExistsByUserNameAsync(Arg.Any<string>(), null, Arg.Any<CancellationToken>()).Returns(false);
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(1);
        var postReader = Substitute.For<ISysPostReader>();
        var deptRepository = Substitute.For<ISysDeptRepository>();
        deptRepository.IsUsableAsync(100L, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new AddSysUserCommandHandler(repository, deptRepository, roleRepository,
            postReader, Substitute.For<ISysConfigRepository>(), Hasher());
        await handler.Handle(new AddSysUserCommand(new SysUserBo
        {
            UserName = "zhangsan",
            NickName = "张三",
            DeptId = 100,
            Password = "Passw0rd!",
            RoleIds = [2]
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(
            Arg.Is<SysUser>(u => u.DeptId == 100), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改用户归属停用部门应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.IsVisibleAsync(5L, Arg.Any<CancellationToken>()).Returns(true);
        var deptRepository = Substitute.For<ISysDeptRepository>();
        deptRepository.IsUsableAsync(100L, Arg.Any<CancellationToken>()).Returns(false);

        var handler = new UpdateSysUserCommandHandler(repository, deptRepository,
            Substitute.For<ISysRoleRepository>(), Substitute.For<ISysPostReader>(), Admin(),
            Substitute.For<IUserSessionManager>(), Substitute.For<ITranslationCacheInvalidator>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysUserCommand(new SysUserBo
            {
                UserId = 5,
                UserName = "zhangsan",
                NickName = "张三",
                DeptId = 100
            }), CancellationToken.None));

        Assert.Equal("部门停用，不允许选择", ex.Message);
        await repository.DidNotReceive().ReplaceRolesAsync(Arg.Any<long>(),
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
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

    // 自我授权防护：非超管不得改本人角色/状态；超管与改他人不受限

    [Fact]
    public async Task 非超管修改本人角色应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.IsVisibleAsync(100L, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new InsertSysUserAuthCommandHandler(repository, Substitute.For<ISysRoleRepository>(),
            NormalUser(userId: 100), Substitute.For<IUserSessionManager>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new InsertSysUserAuthCommand(100, [2]), CancellationToken.None));

        Assert.Equal("不允许修改本人的角色", ex.Message);
        await repository.DidNotReceive().ReplaceRolesAsync(Arg.Any<long>(), Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管修改本人状态应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.IsVisibleAsync(100L, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new ChangeSysUserStatusCommandHandler(repository, NormalUser(userId: 100),
            Substitute.For<IUserSessionManager>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new ChangeSysUserStatusCommand(new SysUserBo { UserId = 100, Status = "1" }),
                CancellationToken.None));

        Assert.Equal("不允许修改本人的状态", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管修改本人资料含角色应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.IsVisibleAsync(100L, Arg.Any<CancellationToken>()).Returns(true);
        var self = SysUser.Create("zhangsan", "张三", null, "sys_user", null, null, "0", null, "hash",
            SystemConstants.Normal, null);
        self.UserId = 100;
        repository.GetAsync(100L, Arg.Any<CancellationToken>()).Returns(self);
        var handler = new UpdateSysUserCommandHandler(repository, Substitute.For<ISysDeptRepository>(),
            Substitute.For<ISysRoleRepository>(), Substitute.For<ISysPostReader>(), NormalUser(userId: 100),
            Substitute.For<IUserSessionManager>(), Substitute.For<ITranslationCacheInvalidator>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysUserCommand(new SysUserBo
            {
                UserId = 100,
                UserName = "zhangsan",
                NickName = "张三",
                RoleIds = [2]
            }), CancellationToken.None));

        Assert.Equal("不允许修改本人的角色或状态", ex.Message);
        await repository.DidNotReceive().ReplaceRolesAsync(Arg.Any<long>(), Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 超管修改本人角色应放行()
    {
        var repository = Substitute.For<ISysUserRepository>();
        var roleRepository = Substitute.For<ISysRoleRepository>();
        roleRepository.CountVisibleAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(1);

        var handler = new InsertSysUserAuthCommandHandler(repository, roleRepository, Admin(userId: 1),
            Substitute.For<IUserSessionManager>());
        await handler.Handle(new InsertSysUserAuthCommand(1, [2]), CancellationToken.None);

        await repository.Received(1).ReplaceRolesAsync(1,
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Contains(2L)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管修改他人状态应放行()
    {
        var user = SysUser.Create("lisi", "李四", null, "sys_user", null, null, "0", null, "hash",
            SystemConstants.Normal, null);
        user.UserId = 200;
        var repository = Substitute.For<ISysUserRepository>();
        repository.IsVisibleAsync(200L, Arg.Any<CancellationToken>()).Returns(true);
        repository.GetAsync(200L, Arg.Any<CancellationToken>()).Returns(user);
        repository.UpdateAsync(Arg.Any<SysUser>(), Arg.Any<CancellationToken>()).Returns(true);
        var sessionManager = Substitute.For<IUserSessionManager>();

        var handler = new ChangeSysUserStatusCommandHandler(repository, NormalUser(userId: 100), sessionManager);
        await handler.Handle(new ChangeSysUserStatusCommand(new SysUserBo { UserId = 200, Status = "1" }),
            CancellationToken.None);

        await repository.Received(1).UpdateAsync(Arg.Is<SysUser>(u => u.Status == "1"),
            Arg.Any<CancellationToken>());
        await sessionManager.Received(1).RevokeByUserAsync(200, Arg.Any<CancellationToken>());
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

    [Fact]
    public async Task 共享演示账号自助改密应直接拒绝且不校验旧密码()
    {
        var user = SysUser.Create(InstallSeedData.DemoAccountUserName, "演示管理员", null, "sys_user", null, null,
            "0", null, "hash", SystemConstants.Normal, null);
        user.UserId = SystemConstants.DemoAccountUserId;
        var repository = Substitute.For<ISysUserRepository>();
        repository.GetAsync(SystemConstants.DemoAccountUserId, Arg.Any<CancellationToken>()).Returns(user);

        // 守卫必须先于旧密码校验：否则共享账号会被拿去与（可能错误的）旧密码比对
        var verifier = Substitute.For<IPasswordVerifier>();

        var handler = new ChangeSysUserPwdCommandHandler(repository, verifier,
            Admin(userId: SystemConstants.DemoAccountUserId), Substitute.For<IUserSessionManager>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new ChangeSysUserPwdCommand("whatever", "NewPassw0rd!"), CancellationToken.None));

        Assert.Equal("演示账号不支持自助修改密码", ex.Message);
        verifier.DidNotReceiveWithAnyArgs().Verify(default!, default!);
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
            Substitute.For<ISysPostReader>(), configRepository, verifier);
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
