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

namespace MudAdmin.UnitTests.SystemManagement.Rbac;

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
