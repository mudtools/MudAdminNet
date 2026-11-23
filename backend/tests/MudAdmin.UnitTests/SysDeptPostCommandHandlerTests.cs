using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests;

/// <summary>岗位应用层用例测试（对应源 SysPostServiceImpl + SysPostController 前置校验）。</summary>
public class SysPostCommandHandlerTests
{
    private static ICurrentUser AdminUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        return user;
    }

    private static ICurrentUser NormalUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(false);
        return user;
    }

    private static ISysDeptRepository DeptRepo(long deptId = 100, string status = SystemConstants.Normal)
    {
        var deptRepository = Substitute.For<ISysDeptRepository>();
        deptRepository.GetAsync(deptId, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = deptId, Status = status });
        return deptRepository;
    }

    [Fact]
    public async Task 新增名称重复应报错且不落库()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.ExistsByNameAsync("董事长", 100L, null, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new AddSysPostCommandHandler(repository, DeptRepo(), AdminUser());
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

        var handler = new AddSysPostCommandHandler(repository, DeptRepo(), AdminUser());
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

        var handler = new AddSysPostCommandHandler(repository, DeptRepo(), AdminUser());
        await handler.Handle(new AddSysPostCommand(new SysPostBo
        {
            DeptId = 100,
            PostCode = "ceo",
            PostName = "董事长",
            PostCategory = "manage",
            PostSort = 1,
            Status = SystemConstants.Normal
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(Arg.Is<SysPost>(e =>
            e.DeptId == 100 && e.PostCode == "ceo" && e.PostName == "董事长"
            && e.PostCategory == "manage" && e.PostSort == 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管在不可见部门下新增岗位应拒绝()
    {
        var repository = Substitute.For<ISysPostRepository>();
        var deptRepository = Substitute.For<ISysDeptRepository>();
        deptRepository.IsVisibleAsync(100L, Arg.Any<CancellationToken>()).Returns(false);

        var handler = new AddSysPostCommandHandler(repository, deptRepository, NormalUser());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysPostCommand(new SysPostBo
            {
                DeptId = 100,
                PostCode = "ceo",
                PostName = "董事长",
                PostSort = 1
            }), CancellationToken.None));

        Assert.Equal("没有权限访问部门数据！", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysPost>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 新增岗位挂停用部门应拒绝()
    {
        var repository = Substitute.For<ISysPostRepository>();

        var handler = new AddSysPostCommandHandler(repository, DeptRepo(status: SystemConstants.Disable), AdminUser());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysPostCommand(new SysPostBo
            {
                DeptId = 100,
                PostCode = "ceo",
                PostName = "董事长",
                PostSort = 1
            }), CancellationToken.None));

        Assert.Equal("部门停用，不允许新增岗位", ex.Message);
    }

    [Fact]
    public async Task 新增岗位挂不存在部门应拒绝()
    {
        var repository = Substitute.For<ISysPostRepository>();
        var deptRepository = Substitute.For<ISysDeptRepository>();
        deptRepository.GetAsync(100L, Arg.Any<CancellationToken>()).Returns((SysDept?)null);

        var handler = new AddSysPostCommandHandler(repository, deptRepository, AdminUser());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysPostCommand(new SysPostBo
            {
                DeptId = 100,
                PostCode = "ceo",
                PostName = "董事长",
                PostSort = 1
            }), CancellationToken.None));

        Assert.Equal("部门不存在，无法新增岗位", ex.Message);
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

        var handler = new UpdateSysPostCommandHandler(repository, Substitute.For<ISysDeptRepository>(),
            userReader, AdminUser());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysPostCommand(new SysPostBo
            {
                Version = 1,
                PostId = 9,
                DeptId = 100,
                PostCode = "ceo",
                PostName = "董事长",
                PostSort = 1,
                Status = SystemConstants.Disable
            }), CancellationToken.None));

        Assert.Equal("该岗位下存在已分配用户，不能禁用!", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysPost>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改应加载聚合并保存()
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);
        entity.PostId = 9;
        var repository = Substitute.For<ISysPostRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.ExistsByCodeAsync(Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>()).Returns(false);
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new UpdateSysPostCommandHandler(repository, Substitute.For<ISysDeptRepository>(),
            Substitute.For<ISysUserReader>(), AdminUser());
        await handler.Handle(new UpdateSysPostCommand(new SysPostBo
        {
                Version = 1,
            PostId = 9,
            DeptId = 100,
            PostCode = "ceo",
            PostName = "总裁",
            PostSort = 2,
            Status = SystemConstants.Normal
        }), CancellationToken.None);

        Assert.Equal("总裁", entity.PostName);
        Assert.Equal(2, entity.PostSort);
        await repository.Received(1).UpdateAsync(entity, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改岗位换到不可见部门应拒绝()
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);
        entity.PostId = 9;
        var repository = Substitute.For<ISysPostRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.ExistsByCodeAsync(Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>()).Returns(false);
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(entity);
        var deptRepository = Substitute.For<ISysDeptRepository>();
        deptRepository.IsVisibleAsync(200L, Arg.Any<CancellationToken>()).Returns(false);

        var handler = new UpdateSysPostCommandHandler(repository, deptRepository,
            Substitute.For<ISysUserReader>(), NormalUser());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysPostCommand(new SysPostBo
            {
                Version = 1,
                PostId = 9,
                DeptId = 200,
                PostCode = "ceo",
                PostName = "董事长",
                PostSort = 1
            }), CancellationToken.None));

        Assert.Equal("没有权限访问部门数据！", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysPost>(), Arg.Any<CancellationToken>());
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

    [Fact]
    public async Task 批量删除含不可见岗位应整体拒绝()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([new SysPost { PostId = 9, PostName = "董事长" }]);
        var userReader = Substitute.For<ISysUserReader>();

        var handler = new DeleteSysPostCommandHandler(repository, userReader);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysPostCommand([9, 10]), CancellationToken.None));

        Assert.Equal("没有权限访问岗位的数据或岗位不存在", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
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

    private static ICurrentUser NormalUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(false);
        return user;
    }

    private static UpdateSysDeptCommandHandler UpdateHandler(ISysDeptRepository repository,
        ICurrentUser? currentUser = null, ISysDeptReader? deptReader = null)
        => new(repository, deptReader ?? Substitute.For<ISysDeptReader>(),
            Substitute.For<ISysUserReader>(), currentUser ?? AdminUser(), Substitute.For<ICacheStore>(),
            Substitute.For<ITranslationCacheInvalidator>(), NullLogger<UpdateSysDeptCommandHandler>.Instance);

    [Fact]
    public async Task 新增父部门停用应报错()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(100L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 100, Ancestors = "0", Status = SystemConstants.Disable });

        var handler = new AddSysDeptCommandHandler(repository, AdminUser(), Substitute.For<ICacheStore>());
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
            .Returns(new SysDept { DeptId = 100, Ancestors = "0", Status = SystemConstants.Normal });

        var cache = Substitute.For<ICacheStore>();
        var handler = new AddSysDeptCommandHandler(repository, AdminUser(), cache);
        await handler.Handle(new AddSysDeptCommand(new SysDeptBo
        {
            ParentId = 100,
            DeptName = "研发部",
            OrderNum = 1
        }), CancellationToken.None);

        await repository.Received(1).AddAsync(
            Arg.Is<SysDept>(e => e.ParentId == 100 && e.Ancestors == "0,100" && e.DeptName == "研发部"),
            Arg.Any<CancellationToken>());
        await cache.Received(1).IncrementAsync(CacheConstants.DeptScopeVersionKey,
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管在不可见父部门下新增部门应拒绝()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(100L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 100, Ancestors = "0", Status = SystemConstants.Normal });
        repository.IsVisibleAsync(100L, Arg.Any<CancellationToken>()).Returns(false);

        var handler = new AddSysDeptCommandHandler(repository, NormalUser(), Substitute.For<ICacheStore>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysDeptCommand(new SysDeptBo
            {
                ParentId = 100,
                DeptName = "研发部",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal("没有权限访问部门数据！", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysDept>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改上级为自己应报错()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(100L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 100, ParentId = 0, Ancestors = "0", DeptName = "研发部" });

        var handler = UpdateHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
            {
                Version = 1,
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
        repository.GetAsync(100L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 100, ParentId = 0, Ancestors = "0", DeptName = "研发部" });
        var deptReader = Substitute.For<ISysDeptReader>();
        deptReader.CountNormalDescendantsAsync(100L, Arg.Any<CancellationToken>()).Returns(1);

        var handler = UpdateHandler(repository, deptReader: deptReader);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
            {
                Version = 1,
                DeptId = 100,
                ParentId = 0,
                DeptName = "研发部",
                OrderNum = 1,
                Status = SystemConstants.Disable
            }), CancellationToken.None));

        Assert.Equal("该部门包含未停用的子部门!", ex.Message);
    }

    [Fact]
    public async Task 修改不传ParentId应在真实父级下做唯一性校验()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.GetAsync(101L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 101, ParentId = 200, Ancestors = "0,200", DeptName = "研发一组" });
        repository.ExistsByNameAsync("研发一组", 200L, 101L, Arg.Any<CancellationToken>()).Returns(true);

        var handler = UpdateHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
            {
                Version = 1,
                DeptId = 101,
                DeptName = "研发一组",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal("修改部门'研发一组'失败，部门名称已存在", ex.Message);
        await repository.Received(1).ExistsByNameAsync("研发一组", 200L, 101L, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 迁移到不存在的父级应显式报错()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.GetAsync(101L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 101, ParentId = 200, Ancestors = "0,200", DeptName = "研发一组" });
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(999L, Arg.Any<CancellationToken>()).Returns((SysDept?)null);

        var handler = UpdateHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
            {
                Version = 1,
                DeptId = 101,
                ParentId = 999,
                DeptName = "研发一组",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal("修改部门'研发一组'失败，上级部门不存在", ex.Message);
    }

    [Fact]
    public async Task 迁移到停用父级应拒绝()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.GetAsync(101L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 101, ParentId = 200, Ancestors = "0,200", DeptName = "研发一组" });
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(300L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 300, ParentId = 0, Ancestors = "0", Status = SystemConstants.Disable });

        var handler = UpdateHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
            {
                Version = 1,
                DeptId = 101,
                ParentId = 300,
                DeptName = "研发一组",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal("修改部门'研发一组'失败，部门停用，不允许选择", ex.Message);
    }

    [Fact]
    public async Task 迁移到自身后代应拒绝()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.GetAsync(101L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 101, ParentId = 200, Ancestors = "0,200", DeptName = "研发一组" });
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        // 新父级 102 是 101 的直接子部门（其祖级链含 101）
        repository.GetAsync(102L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 102, ParentId = 101, Ancestors = "0,200,101", Status = SystemConstants.Normal });

        var handler = UpdateHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
            {
                Version = 1,
                DeptId = 101,
                ParentId = 102,
                DeptName = "研发一组",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal("修改部门'研发一组'失败，不能将部门移动到自身或其子部门下", ex.Message);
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
            Status = SystemConstants.Normal
        };
        var parent = new SysDept { DeptId = 100, ParentId = 0, Ancestors = "0", Status = SystemConstants.Disable };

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
            Substitute.For<ISysUserReader>(), AdminUser(), cache,
            Substitute.For<ITranslationCacheInvalidator>(),
            NullLogger<UpdateSysDeptCommandHandler>.Instance);
        await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
        {
                Version = 1,
            DeptId = 101,
            ParentId = 100,
            DeptName = "研发一组",
            OrderNum = 1,
            Status = SystemConstants.Normal
        }), CancellationToken.None);

        Assert.Equal(SystemConstants.Normal, parent.Status);
        await repository.Received(1).UpdateAsync(parent, Arg.Any<CancellationToken>());
        await cache.Received(1).IncrementAsync(CacheConstants.DeptScopeVersionKey,
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 级联启用含不可见祖先应跳过且不抛异常()
    {
        var entity = new SysDept
        {
            DeptId = 101,
            ParentId = 100,
            Ancestors = "0,100",
            DeptName = "研发一组",
            Status = SystemConstants.Normal
        };
        var parent = new SysDept { DeptId = 100, ParentId = 0, Ancestors = "0", Status = SystemConstants.Disable };

        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(101L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.UpdateAsync(entity, Arg.Any<CancellationToken>()).Returns(true);
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([parent]);
        repository.IsVisibleAsync(101L, Arg.Any<CancellationToken>()).Returns(true);
        repository.IsVisibleAsync(100L, Arg.Any<CancellationToken>()).Returns(false);

        var handler = UpdateHandler(repository, currentUser: NormalUser());
        await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
        {
                Version = 1,
            DeptId = 101,
            ParentId = 100,
            DeptName = "研发一组",
            OrderNum = 1,
            Status = SystemConstants.Normal
        }), CancellationToken.None);

        Assert.Equal(SystemConstants.Disable, parent.Status);
        await repository.DidNotReceive().UpdateAsync(parent, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 删除默认部门应返回警告码()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        var handler = new DeleteSysDeptCommandHandler(repository, Substitute.For<ISysDeptReader>(),
            Substitute.For<ISysPostReader>(), Substitute.For<ISysUserReader>(), Substitute.For<ISysRoleRepository>(),
            AdminUser(), Substitute.For<ICacheStore>(), Substitute.For<ITranslationCacheInvalidator>());

        var ex = await Assert.ThrowsAsync<ServiceWarnException>(async () =>
            await handler.Handle(new DeleteSysDeptCommand(SystemConstants.DefaultDeptId), CancellationToken.None));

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
            Substitute.For<ISysUserReader>(), Substitute.For<ISysRoleRepository>(), AdminUser(),
            Substitute.For<ICacheStore>(), Substitute.For<ITranslationCacheInvalidator>());
        var ex = await Assert.ThrowsAsync<ServiceWarnException>(async () =>
            await handler.Handle(new DeleteSysDeptCommand(100), CancellationToken.None));

        Assert.Equal("存在下级部门,不允许删除", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非超管删除不可见部门应报权限错误而非占用信息()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.IsVisibleAsync(100L, Arg.Any<CancellationToken>()).Returns(false);
        var deptReader = Substitute.For<ISysDeptReader>();
        deptReader.CountChildrenAsync(100L, Arg.Any<CancellationToken>()).Returns(1);

        var handler = new DeleteSysDeptCommandHandler(repository, deptReader, Substitute.For<ISysPostReader>(),
            Substitute.For<ISysUserReader>(), Substitute.For<ISysRoleRepository>(), NormalUser(),
            Substitute.For<ICacheStore>(), Substitute.For<ITranslationCacheInvalidator>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysDeptCommand(100), CancellationToken.None));

        Assert.Equal("没有权限访问部门数据！", ex.Message);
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

        var handler = new DeleteSysDeptCommandHandler(repository, deptReader, postReader, userReader,
            Substitute.For<ISysRoleRepository>(), AdminUser(), Substitute.For<ICacheStore>(),
            Substitute.For<ITranslationCacheInvalidator>());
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

        var tooLong = new string('部', SysDept.MaxDeptNameLength + 1);
        Assert.Throws<DomainException>(() => SysDept.Create(0, tooLong, null, 1, null, null, null, null, "0"));
    }

    [Fact]
    public void 部门电话与邮箱限长()
    {
        var longPhone = new string('1', SysDept.MaxPhoneLength + 1);
        Assert.Throws<DomainException>(() => SysDept.Create(0, "研发部", null, 1, null, longPhone, null, null, "0"));

        var longEmail = new string('a', SysDept.MaxEmailLength + 1);
        Assert.Throws<DomainException>(() => SysDept.Create(0, "研发部", null, 1, null, null, longEmail, null, "0"));
    }

    [Fact]
    public void 部门新增应拼接父级祖级列表()
    {
        var entity = SysDept.Create(100, "研发部", "dept", 1, 1, null, null, null, "0,10");
        Assert.Equal("0,10,100", entity.Ancestors);
        Assert.Equal(SystemConstants.Normal, entity.Status);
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

        var longCode = new string('c', SysPost.MaxPostCodeLength + 1);
        Assert.Throws<DomainException>(() => SysPost.Create(1, longCode, "岗位", null, 1, null, null));

        var longName = new string('名', SysPost.MaxPostNameLength + 1);
        Assert.Throws<DomainException>(() => SysPost.Create(1, "code", longName, null, 1, null, null));
    }

    [Fact]
    public void 岗位停用与启用应幂等()
    {
        var entity = SysPost.Create(1, "code", "岗位", null, 1, SystemConstants.Normal, null);
        entity.Disable();
        entity.Disable();
        Assert.True(entity.IsDisabled);

        entity.Enable();
        Assert.False(entity.IsDisabled);
    }
}
