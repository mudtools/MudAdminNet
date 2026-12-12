using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Composition.Web;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Persistence.Primitives;

/// <summary>乐观锁 Handler 测试（编辑主链过期版本报冲突、缺失版本被领域拒绝、行内操作弱 CAS）。</summary>
public class ConcurrencyHandlerTests
{
    private static ICurrentUser AdminUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        return user;
    }

    private static SysPost Post()
    {
        var entity = SysPost.Create(100, "ceo", "董事长", null, 1, SystemConstants.Normal, null);
        entity.PostId = 9;
        entity.Version = 5;
        return entity;
    }

    [Fact]
    public async Task 编辑岗位传过期版本应报并发冲突()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(Post());
        repository.UpdateAsync(Arg.Any<SysPost>(), Arg.Any<CancellationToken>()).Returns(false);
        var deptRepository = Substitute.For<ISysDeptRepository>();
        deptRepository.GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SysDept { DeptId = 100, Status = SystemConstants.Normal });

        var handler = new UpdateSysPostCommandHandler(repository, deptRepository,
            Substitute.For<ISysUserReader>(), AdminUser());
        var ex = await Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await handler.Handle(new UpdateSysPostCommand(new SysPostBo
            {
                PostId = 9,
                DeptId = 100,
                PostCode = "ceo",
                PostName = "总裁",
                PostSort = 1,
                Version = 4
            }), CancellationToken.None));

        Assert.Equal("数据已被他人修改，请刷新后重试", ex.Message);
    }

    [Fact]
    public async Task 编辑主链缺失版本应被领域拒绝()
    {
        var repository = Substitute.For<ISysPostRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(Post());

        var handler = new UpdateSysPostCommandHandler(repository, Substitute.For<ISysDeptRepository>(),
            Substitute.For<ISysUserReader>(), AdminUser());
        var ex = await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new UpdateSysPostCommand(new SysPostBo
            {
                PostId = 9,
                DeptId = 100,
                PostCode = "ceo",
                PostName = "总裁",
                PostSort = 1
            }), CancellationToken.None));

        Assert.Equal("数据版本缺失或非法，请刷新后重试", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysPost>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 行内操作不传版本应正常走弱CAS()
    {
        // 修改角色状态（行内操作）：不调 MarkExpectedVersion，以加载版本为期望
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);
        role.RoleId = 9;
        role.Version = 5;
        var repository = Substitute.For<ISysRoleRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>()).Returns(role);
        repository.UpdateAsync(Arg.Any<SysRole>(), Arg.Any<CancellationToken>()).Returns(true);

        var handler = new ChangeSysRoleStatusCommandHandler(repository, Substitute.For<ISysUserReader>(), AdminUser());
        await handler.Handle(new ChangeSysRoleStatusCommand(new SysRoleBo
        {
            RoleId = 9,
            Status = SystemConstants.Normal
        }), CancellationToken.None);

        // 未标记期望版本：实体版本保持加载值（弱 CAS）
        Assert.Equal(5, role.Version);
        await repository.Received(1).UpdateAsync(role, Arg.Any<CancellationToken>());
    }
}
