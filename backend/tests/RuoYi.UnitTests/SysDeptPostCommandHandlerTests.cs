using NSubstitute;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Application.System;
using RuoYi.Application.System.Ports;
using RuoYi.SharedKernel.Domain;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.UnitTests;

/// <summary>岗位应用层用例测试（对应源 SysPostServiceImpl + SysPostController 前置校验）。</summary>
public class SysPostCommandHandlerTests
{
    [Fact]
    public async Task 新增名称重复应报错且不落库()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.ExistsByNameAsync("董事长", 100L, null, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new AddSysPostCommandHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysPostCommand(new SysPostBo
            {
                DeptId = 100,
                PostCode = "ceo",
                PostName = "董事长",
                PostSort = 1
            }), CancellationToken.None));

        Assert.Equal("新增岗位'董事长'失败，岗位名称已存在", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysPost>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增编码重复应报错()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>()).Returns(false);
        repository.ExistsByCodeAsync("ceo", null, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new AddSysPostCommandHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysPostCommand(new SysPostBo
            {
                DeptId = 100,
                PostCode = "ceo",
                PostName = "董事长",
                PostSort = 1
            }), CancellationToken.None));

        Assert.Equal("新增岗位'董事长'失败，岗位编码已存在", ex.Message);
    }

    [Fact]
    public async Task 新增应通过聚合工厂创建()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>()).Returns(false);
        repository.ExistsByCodeAsync(Arg.Any<string>(), null, Arg.Any<CancellationToken>()).Returns(false);

        var handler = new AddSysPostCommandHandler(repository);
        await handler.Handle(new AddSysPostCommand(new SysPostBo
        {
            DeptId = 100,
            PostCode = "ceo",
            PostName = "董事长",
            PostCategory = "manage",
            PostSort = 1,
            Status = SystemConstants.NORMAL
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(Arg.Is<SysPost>(e =>
            e.DeptId == 100 && e.PostCode == "ceo" && e.PostName == "董事长"
            && e.PostCategory == "manage" && e.PostSort == 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 停用已分配用户的岗位应报错()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.ExistsByCodeAsync(Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>()).Returns(false);
        var userReader = Substitute.For<ISysUserReader>();
        userReader.CountByPostAsync(9L, Arg.Any<CancellationToken>()).Returns(2);

        var handler = new UpdateSysPostCommandHandler(repository, userReader);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysPostCommand(new SysPostBo
            {
                PostId = 9,
                DeptId = 100,
                PostCode = "ceo",
                PostName = "董事长",
                PostSort = 1,
                Status = SystemConstants.DISABLE
            }), CancellationToken.None));

        Assert.Equal("该岗位下存在已分配用户，不能禁用!", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysPost>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改应加载聚合并保存()
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.NORMAL, null);
        entity.PostId = 9;
        var repository = Substitute.For<ISysPostRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.ExistsByCodeAsync(Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>()).Returns(false);
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new UpdateSysPostCommandHandler(repository, Substitute.For<ISysUserReader>());
        await handler.Handle(new UpdateSysPostCommand(new SysPostBo
        {
            PostId = 9,
            DeptId = 100,
            PostCode = "ceo",
            PostName = "总裁",
            PostSort = 2,
            Status = SystemConstants.NORMAL
        }), CancellationToken.None);

        Assert.Equal("总裁", entity.PostName);
        Assert.Equal(2, entity.PostSort);
        await repository.Received(1).UpdateAsync(entity, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除已分配岗位应报错且不删除()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new SysPost { PostId = 9, PostName = "董事长" }]);
        var userReader = Substitute.For<ISysUserReader>();
        userReader.CountByPostAsync(9L, Arg.Any<CancellationToken>()).Returns(1);

        var handler = new DeleteSysPostCommandHandler(repository, userReader);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysPostCommand([9]), CancellationToken.None));

        Assert.Equal("董事长已分配，不能删除!", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除未分配岗位应批量删除()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new SysPost { PostId = 9, PostName = "董事长" }]);
        var userReader = Substitute.For<ISysUserReader>();
        userReader.CountByPostAsync(9L, Arg.Any<CancellationToken>()).Returns(0);

        var handler = new DeleteSysPostCommandHandler(repository, userReader);
        await handler.Handle(new DeleteSysPostCommand([9]), CancellationToken.None);

        await repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids => ids.Contains(9L)),
            Arg.Any<CancellationToken>());
    }
}

/// <summary>部门应用层用例测试（对应源 SysDeptServiceImpl + 控制器前置校验）。</summary>
public class SysDeptCommandHandlerTests
{
    private static ICurrentUser AdminUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        return user;
    }

    [Fact]
    public async Task 新增父部门停用应报错()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(100L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 100, Ancestors = "0", Status = SystemConstants.DISABLE });

        var handler = new AddSysDeptCommandHandler(repository, Substitute.For<ICacheStore>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysDeptCommand(new SysDeptBo
            {
                ParentId = 100,
                DeptName = "研发部",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal("部门停用，不允许新增", ex.Message);
    }

    [Fact]
    public async Task 新增应拼接祖级列表()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(100L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 100, Ancestors = "0", Status = SystemConstants.NORMAL });

        var cache = Substitute.For<ICacheStore>();
        var handler = new AddSysDeptCommandHandler(repository, cache);
        await handler.Handle(new AddSysDeptCommand(new SysDeptBo
        {
            ParentId = 100,
            DeptName = "研发部",
            OrderNum = 1
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(
            Arg.Is<SysDept>(e => e.ParentId == 100 && e.Ancestors == "0,100" && e.DeptName == "研发部"),
            Arg.Any<CancellationToken>());
        await cache.Received(1).IncrementAsync(CacheConstants.DEPT_SCOPE_VERSION_KEY,
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改上级为自己应报错()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var handler = new UpdateSysDeptCommandHandler(repository, Substitute.For<ISysDeptReader>(),
            Substitute.For<ISysUserReader>(), AdminUser(), Substitute.For<ICacheStore>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
            {
                DeptId = 100,
                ParentId = 100,
                DeptName = "研发部",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal("修改部门'研发部'失败，上级部门不能是自己", ex.Message);
    }

    [Fact]
    public async Task 停用存在未停用子部门应报错()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var deptReader = Substitute.For<ISysDeptReader>();
        deptReader.CountNormalDescendantsAsync(100L, Arg.Any<CancellationToken>()).Returns(1);

        var handler = new UpdateSysDeptCommandHandler(repository, deptReader, Substitute.For<ISysUserReader>(),
            AdminUser(), Substitute.For<ICacheStore>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
            {
                DeptId = 100,
                ParentId = 0,
                DeptName = "研发部",
                OrderNum = 1,
                Status = SystemConstants.DISABLE
            }), CancellationToken.None));

        Assert.Equal("该部门包含未停用的子部门!", ex.Message);
    }

    [Fact]
    public async Task 修改为启用应级联启用上级部门()
    {
        var entity = new SysDept
        {
            DeptId = 101,
            ParentId = 100,
            Ancestors = "0,100",
            DeptName = "研发一组",
            Status = SystemConstants.NORMAL
        };
        var parent = new SysDept { DeptId = 100, ParentId = 0, Ancestors = "0", Status = SystemConstants.DISABLE };

        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(101L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(true);
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([parent]);
        repository.UpdateAsync(parent, Arg.Any<CancellationToken>()).Returns(true);

        var cache = Substitute.For<ICacheStore>();
        var handler = new UpdateSysDeptCommandHandler(repository, Substitute.For<ISysDeptReader>(),
            Substitute.For<ISysUserReader>(), AdminUser(), cache);
        await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
        {
            DeptId = 101,
            ParentId = 100,
            DeptName = "研发一组",
            OrderNum = 1,
            Status = SystemConstants.NORMAL
        }), CancellationToken.None);

        Assert.Equal(SystemConstants.NORMAL, parent.Status);
        await repository.Received(1).UpdateAsync(parent, Arg.Any<CancellationToken>());
        await cache.Received(1).IncrementAsync(CacheConstants.DEPT_SCOPE_VERSION_KEY,
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除默认部门应返回警告码()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        var handler = new DeleteSysDeptCommandHandler(repository, Substitute.For<ISysDeptReader>(),
            Substitute.For<ISysPostReader>(), Substitute.For<ISysUserReader>(), AdminUser(), Substitute.For<ICacheStore>());

        var ex = await Assert.ThrowsAsync<ServiceWarnException>(async () =>
            await handler.Handle(new DeleteSysDeptCommand(SystemConstants.DEFAULT_DEPT_ID), CancellationToken.None));

        Assert.Equal("默认部门,不允许删除", ex.Message);
        Assert.Equal(601, ex.Code);
    }

    [Fact]
    public async Task 删除存在下级部门应返回警告码()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        var deptReader = Substitute.For<ISysDeptReader>();
        deptReader.CountChildrenAsync(100L, Arg.Any<CancellationToken>()).Returns(1);

        var handler = new DeleteSysDeptCommandHandler(repository, deptReader, Substitute.For<ISysPostReader>(),
            Substitute.For<ISysUserReader>(), AdminUser(), Substitute.For<ICacheStore>());
        var ex = await Assert.ThrowsAsync<ServiceWarnException>(async () =>
            await handler.Handle(new DeleteSysDeptCommand(100), CancellationToken.None));

        Assert.Equal("存在下级部门,不允许删除", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除存在用户与岗位应返回警告码()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        var deptReader = Substitute.For<ISysDeptReader>();
        var userReader = Substitute.For<ISysUserReader>();
        var postReader = Substitute.For<ISysPostReader>();
        userReader.ExistsInDeptAsync(100L, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new DeleteSysDeptCommandHandler(repository, deptReader, postReader, userReader, AdminUser(),
            Substitute.For<ICacheStore>());
        var userEx = await Assert.ThrowsAsync<ServiceWarnException>(async () =>
            await handler.Handle(new DeleteSysDeptCommand(100), CancellationToken.None));
        Assert.Equal("部门存在用户,不允许删除", userEx.Message);

        userReader.ExistsInDeptAsync(100L, Arg.Any<CancellationToken>()).Returns(false);
        postReader.CountByDeptAsync(100L, Arg.Any<CancellationToken>()).Returns(1);
        var postEx = await Assert.ThrowsAsync<ServiceWarnException>(async () =>
            await handler.Handle(new DeleteSysDeptCommand(100), CancellationToken.None));
        Assert.Equal("部门存在岗位,不允许删除", postEx.Message);
    }
}

/// <summary>部门/岗位领域规则测试：不变量、祖级列表维护、状态流转。</summary>
public class SysDeptPostDomainTests
{
    [Fact]
    public void 部门名称必填且限长()
    {
        Assert.Throws<DomainException>(() => SysDept.Create(0, null, null, 1, null, null, null, null, "0"));
        Assert.Throws<DomainException>(() => SysDept.Create(0, "  ", null, 1, null, null, null, null, "0"));

        var tooLong = new string('部', SysDept.MAX_DEPT_NAME_LENGTH + 1);
        Assert.Throws<DomainException>(() => SysDept.Create(0, tooLong, null, 1, null, null, null, null, "0"));
    }

    [Fact]
    public void 部门电话与邮箱限长()
    {
        var longPhone = new string('1', SysDept.MAX_PHONE_LENGTH + 1);
        Assert.Throws<DomainException>(() => SysDept.Create(0, "研发部", null, 1, null, longPhone, null, null, "0"));

        var longEmail = new string('a', SysDept.MAX_EMAIL_LENGTH + 1);
        Assert.Throws<DomainException>(() => SysDept.Create(0, "研发部", null, 1, null, null, longEmail, null, "0"));
    }

    [Fact]
    public void 部门新增应拼接父级祖级列表()
    {
        var entity = SysDept.Create(100, "研发部", "dept", 1, 1, null, null, null, "0,10");
        Assert.Equal("0,10,100", entity.Ancestors);
        Assert.Equal(SystemConstants.NORMAL, entity.Status);
    }

    [Fact]
    public void 部门迁移应重算祖先并级联后代()
    {
        var target = SysDept.Create(0, "总部", null, 1, null, null, null, null, "0");
        target.DeptId = 200;
        target.Ancestors = "0";

        var entity = SysDept.Create(100, "研发部", null, 1, null, null, null, null, "0");
        entity.DeptId = 101;
        entity.Ancestors = "0,100";

        var oldAncestors = entity.Ancestors;
        entity.MoveTo(target);
        Assert.Equal(200, entity.ParentId);
        Assert.Equal("0,200", entity.Ancestors);

        var child = SysDept.Create(101, "研发一组", null, 1, null, null, null, null, "0,100");
        child.DeptId = 102;
        child.Ancestors = "0,100,101";
        child.RebaseAncestors(oldAncestors, entity.Ancestors);
        Assert.Equal("0,200,101", child.Ancestors);
    }

    [Fact]
    public void 祖级列表解析应忽略非法项()
    {
        Assert.Empty(SysDept.ParseAncestors(null));
        Assert.Equal([10L, 20L], SysDept.ParseAncestors("0,10,x,20,-1"));
    }

    [Fact]
    public void 岗位编码与名称必填且限长()
    {
        Assert.Throws<DomainException>(() => SysPost.Create(1, null, "岗位", null, 1, null, null));
        Assert.Throws<DomainException>(() => SysPost.Create(1, "code", "", null, 1, null, null));
        Assert.Throws<DomainException>(() => SysPost.Create(0, "code", "岗位", null, 1, null, null));

        var longCode = new string('c', SysPost.MAX_POST_CODE_LENGTH + 1);
        Assert.Throws<DomainException>(() => SysPost.Create(1, longCode, "岗位", null, 1, null, null));

        var longName = new string('名', SysPost.MAX_POST_NAME_LENGTH + 1);
        Assert.Throws<DomainException>(() => SysPost.Create(1, "code", longName, null, 1, null, null));
    }

    [Fact]
    public void 岗位停用与启用应幂等()
    {
        var entity = SysPost.Create(1, "code", "岗位", null, 1, SystemConstants.NORMAL, null);
        entity.Disable();
        entity.Disable();
        Assert.True(entity.IsDisabled);

        entity.Enable();
        Assert.False(entity.IsDisabled);
    }
}
