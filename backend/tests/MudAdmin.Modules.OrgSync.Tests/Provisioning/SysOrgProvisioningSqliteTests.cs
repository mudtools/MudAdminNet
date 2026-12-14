using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using FreeSql;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Tests.Provisioning;

/// <summary>
/// 系统组织写入端口的真实 SQLite 回归：主部门冗余列与 sys_user_dept 同事务一致、超管保护、
/// 唯一性不落半成品、批处理随环境事务整体回滚、祖级链迁移重算。
/// </summary>
public sealed class SysOrgProvisioningSqliteTests : IAsyncLifetime
{
    private const long RootDeptId = 1761400000000022000;
    private const long ChildDeptId = 1761400000000022001;
    private const long OtherDeptId = 1761400000000022002;

    private readonly OrgSyncTestDatabase _database = new();
    private SysOrgProvisioning _provisioning = null!;
    private SysDeptRepository _deptRepository = null!;
    private SysUserRepository _userRepository = null!;

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        var currentUser = AdminUser();
        _deptRepository = new SysDeptRepository(_database.Fsql, currentUser, Substitute.For<IDataScopeService>());
        _userRepository = new SysUserRepository(_database.Fsql, currentUser, Substitute.For<IDataScopeService>());
        _provisioning = new SysOrgProvisioning(
            _deptRepository,
            _userRepository,
            new SysSocialRepository(_database.Fsql),
            Substitute.For<IUserSessionManager>(),
            new PlainPasswordVerifier(),
            NullLogger<SysOrgProvisioning>.Instance);
    }

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task 新建部门应写祖先链且迁移后重算子树()
    {
        var root = await _provisioning.UpsertDeptAsync(new OrgDeptUpsert(null, 0, "总公司", 1, null, null, null, true));
        var child = await _provisioning.UpsertDeptAsync(new OrgDeptUpsert(null, root, "研发部", 1, null, null, null, true));

        Assert.Equal("0,0", (await _deptRepository.GetAsync(root))!.Ancestors);
        Assert.Equal($"0,0,{root}", (await _deptRepository.GetAsync(child))!.Ancestors);

        var newParent = await _provisioning.UpsertDeptAsync(new OrgDeptUpsert(null, 0, "研究院", 2, null, null, null, true));
        await _provisioning.MoveDeptAsync(child, newParent);

        var moved = await _deptRepository.GetAsync(child);
        Assert.Equal(newParent, moved!.ParentId);
        Assert.Equal($"0,0,{newParent}", moved.Ancestors);
    }

    [Fact]
    public async Task 新建用户应同时落主部门冗余列与关联表()
    {
        await SeedDeptsAsync();

        var result = await _provisioning.UpsertUserAsync(UserUpsert(null, "zhangsan", "张三", PrimaryDeptId: ChildDeptId,
            deptIds: [RootDeptId, ChildDeptId]));

        Assert.True(result.Created);
        Assert.NotEqual(0, result.UserId);

        var user = await _userRepository.GetAsync(result.UserId);
        Assert.Equal(ChildDeptId, user!.DeptId);

        var rows = await _userRepository.GetDeptIdsAsync(result.UserId);
        Assert.Equal([ChildDeptId, RootDeptId], rows);
        Assert.Equal(ChildDeptId, await _userRepository.GetPrimaryDeptIdAsync(result.UserId));
    }

    [Fact]
    public async Task 更新用户部门集合应清除旧行并同步冗余列()
    {
        await SeedDeptsAsync();
        var created = await _provisioning.UpsertUserAsync(UserUpsert(null, "lisi", "李四", PrimaryDeptId: RootDeptId,
            deptIds: [RootDeptId, ChildDeptId]));
        Assert.True(created.Created);

        var updated = await _provisioning.UpsertUserAsync(UserUpsert(created.UserId, "lisi", "李四改",
            PrimaryDeptId: OtherDeptId, deptIds: [OtherDeptId]));
        Assert.False(updated.Created);

        var rows = await _userRepository.GetDeptIdsAsync(created.UserId);
        Assert.Equal([OtherDeptId], rows);
        Assert.Equal(OtherDeptId, (await _userRepository.GetAsync(created.UserId))!.DeptId);
    }

    [Fact]
    public async Task 主部门不属于部门集合应被拒绝()
    {
        await SeedDeptsAsync();

        await Assert.ThrowsAsync<OrgSyncInvariantException>(() => _provisioning.UpsertUserAsync(
            UserUpsert(null, "wangwu", "王五", PrimaryDeptId: OtherDeptId, deptIds: [RootDeptId])));
    }

    [Fact]
    public async Task 超管账号不得被三方同步修改或停用()
    {
        await Assert.ThrowsAsync<ServiceException>(() => _provisioning.UpsertUserAsync(
            UserUpsert(SystemConstants.SuperAdminUserId, "admin", "超管", PrimaryDeptId: RootDeptId,
                deptIds: [RootDeptId])));

        var session = Substitute.For<IUserSessionManager>();
        var provisioning = new SysOrgProvisioning(_deptRepository, _userRepository,
            new SysSocialRepository(_database.Fsql), session, new PlainPasswordVerifier(),
            NullLogger<SysOrgProvisioning>.Instance);
        await Assert.ThrowsAsync<ServiceException>(() => provisioning.SetUserEnabledAsync(
            SystemConstants.SuperAdminUserId, false));
        await session.DidNotReceiveWithAnyArgs().RevokeByUserAsync(default, default);
    }

    [Fact]
    public async Task 唯一性冲突应返回失败且不落半成品用户()
    {
        await SeedDeptsAsync();
        var first = await _provisioning.UpsertUserAsync(UserUpsert(null, "zhaoliu", "赵六",
            PrimaryDeptId: RootDeptId, deptIds: [RootDeptId]));
        Assert.True(first.Created);

        var duplicate = await _provisioning.UpsertUserAsync(UserUpsert(null, "sunqi", "赵六",
            PrimaryDeptId: RootDeptId, deptIds: [RootDeptId]));

        Assert.False(duplicate.Created);
        Assert.Equal(0, duplicate.UserId);
        Assert.Contains(duplicate.Warnings, warning => warning.Contains("昵称已存在"));
        var count = await _database.Fsql.Select<SysUser>().Where(a => a.NickName == "赵六").CountAsync();
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task 批处理应随环境事务整体回滚()
    {
        await SeedDeptsAsync();

        using var manager = new UnitOfWorkManager(_database.Fsql);
        using var unitOfWork = manager.Begin(Propagation.Required);
        var orm = manager.Orm;
        var repos = new SysOrgProvisioning(
            new SysDeptRepository(orm, AdminUser(), Substitute.For<IDataScopeService>()),
            new SysUserRepository(orm, AdminUser(), Substitute.For<IDataScopeService>()),
            new SysSocialRepository(orm),
            Substitute.For<IUserSessionManager>(),
            new PlainPasswordVerifier(),
            NullLogger<SysOrgProvisioning>.Instance);

        var results = await repos.UpsertUsersAsync(new[]
        {
            UserUpsert(null, "rollback-a", "回滚甲", PrimaryDeptId: RootDeptId, deptIds: [RootDeptId],
                phone: "13900000001"),
            UserUpsert(null, "rollback-b", "回滚乙", PrimaryDeptId: ChildDeptId, deptIds: [ChildDeptId],
                phone: "13900000002")
        });
        Assert.Equal(2, results.Count(result => result.Created));

        // 不变量破坏（并发冲突语义）上抛即整批回滚：这里直接回滚，验证无任何残留行
        unitOfWork.Rollback();

        Assert.Equal(0, await _database.Fsql.Select<SysUser>()
            .Where(a => a.UserName == "rollback-a" || a.UserName == "rollback-b").CountAsync());
        Assert.Equal(0, await _database.Fsql.Select<SysUserDept>()
            .Where(a => a.UserId == results[0].UserId || a.UserId == results[1].UserId).CountAsync());
    }

    private async Task SeedDeptsAsync()
    {
        if (await _deptRepository.GetAsync(RootDeptId) is null)
        {
            var root = SysDept.Create(0, "总公司", null, 1, null, null, null, SystemConstants.Normal, null);
            root.DeptId = RootDeptId;
            await _deptRepository.AddAsync(root);
        }
        if (await _deptRepository.GetAsync(ChildDeptId) is null)
        {
            var child = SysDept.Create(RootDeptId, "研发部", null, 1, null, null, null, SystemConstants.Normal, "0");
            child.DeptId = ChildDeptId;
            await _deptRepository.AddAsync(child);
        }
        if (await _deptRepository.GetAsync(OtherDeptId) is null)
        {
            var other = SysDept.Create(0, "其他部", null, 2, null, null, null, SystemConstants.Normal, null);
            other.DeptId = OtherDeptId;
            await _deptRepository.AddAsync(other);
        }
    }

    private static ICurrentUser AdminUser()
    {
        var user = Substitute.For<ICurrentUser>();
        // 用户ID等于内置超管ID即为超管（LoginUser.IsSuperAdmin 的唯一判定来源之一）
        user.LoginUser.Returns(new LoginUser { UserId = SystemConstants.SuperAdminUserId, DeptId = RootDeptId });
        return user;
    }

    private static OrgUserUpsert UserUpsert(long? localUserId, string userName, string nickName,
        long PrimaryDeptId, IReadOnlyList<long> deptIds, string? phone = null)
        => new(localUserId, userName, nickName, "E-" + userName, $"{userName}@example.com",
            phone ?? $"1380000{userName.Length:0000}", "0", null, PrimaryDeptId, deptIds, null, true, null);

    /// <summary>测试用口令哈希器：只做可逆占位，不参与生产校验语义。</summary>
    private sealed class PlainPasswordVerifier : IPasswordVerifier
    {
        public string Hash(string password) => "hash:" + password;

        public bool Verify(string hashedPassword, string providedPassword)
            => hashedPassword == "hash:" + providedPassword;
    }
}
