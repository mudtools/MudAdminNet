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
using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.UnitTests.SystemManagement.Rbac;

/// <summary>部门应用层用例测试。</summary>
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
    public async Task 新增超过八层应拒绝()
    {
        var repository = Substitute.For<ISysDeptRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        // 祖级链含 7 个有效 ID：父级位于第 8 层，新子节点将是第 9 层
        repository.GetAsync(100L, Arg.Any<CancellationToken>())
            .Returns(new SysDept
            {
                DeptId = 100,
                Ancestors = "0,1,2,3,4,5,6,7",
                Status = SystemConstants.Normal
            });

        var handler = new AddSysDeptCommandHandler(repository, AdminUser(), Substitute.For<ICacheStore>());
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysDeptCommand(new SysDeptBo
            {
                ParentId = 100,
                DeptName = "研发部",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal($"新增部门'研发部'失败，层级深度最多 {TreeImportLimits.MaxDepth} 层", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysDept>(), Arg.Any<CancellationToken>());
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
    public async Task 迁移使子树超过八层应拒绝()
    {
        var child = new SysDept
        {
            DeptId = 102,
            ParentId = 101,
            Ancestors = "0,200,101",
            DeptName = "研发二组"
        };
        var repository = Substitute.For<ISysDeptRepository>();
        repository.GetAsync(101L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 101, ParentId = 200, Ancestors = "0,200", DeptName = "研发一组" });
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        // 新父级位于第 7 层：101(含子树) 挂过去后子节点深度为 7+1+1=9
        repository.GetAsync(300L, Arg.Any<CancellationToken>())
            .Returns(new SysDept
            {
                DeptId = 300,
                Ancestors = "0,1,2,3,4,5,6",
                Status = SystemConstants.Normal
            });
        repository.GetDescendantsAsync(101L, Arg.Any<CancellationToken>()).Returns([child]);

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

        Assert.Equal($"修改部门'研发一组'失败，层级深度最多 {TreeImportLimits.MaxDepth} 层", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysDept>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 迁移未超上限应级联重算后代祖级链()
    {
        var child = new SysDept
        {
            DeptId = 102,
            ParentId = 101,
            Ancestors = "0,200,101",
            DeptName = "研发二组"
        };
        var repository = Substitute.For<ISysDeptRepository>();
        repository.GetAsync(101L, Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 101, ParentId = 200, Ancestors = "0,200", DeptName = "研发一组" });
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        repository.GetAsync(300L, Arg.Any<CancellationToken>())
            .Returns(new SysDept
            {
                DeptId = 300,
                Ancestors = "0,1",
                Status = SystemConstants.Normal
            });
        repository.GetDescendantsAsync(101L, Arg.Any<CancellationToken>()).Returns([child]);
        repository.UpdateAsync(Arg.Any<SysDept>(), Arg.Any<CancellationToken>()).Returns(true);

        var handler = UpdateHandler(repository);
        await handler.Handle(new UpdateSysDeptCommand(new SysDeptBo
        {
            Version = 1,
            DeptId = 101,
            ParentId = 300,
            DeptName = "研发一组",
            OrderNum = 1
        }), CancellationToken.None);

        Assert.Equal("0,1,300,101", child.Ancestors);
        await repository.Received(1).UpdateAsync(child, Arg.Any<CancellationToken>());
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
