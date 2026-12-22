using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

using MudAdmin.UnitTests.Testing;

namespace MudAdmin.UnitTests.Persistence.ReadModels;

/// <summary>
/// 角色下拉「可授予角色」口径回归：optionselect 按当前用户、授权回显按目标用户，
/// 两条路径共用 UserQueries.FilterGrantableRoles，非超管主体一律剔除超管角色。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class SysRoleOptionsQueryTests : IDisposable
{
    private const long NormalUserId = 2L;
    private const long NormalRoleId = 1761300000000000099L;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_role_options_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly ICurrentUser _admin;
    private readonly ICurrentUser _normalUser;
    private readonly IDataScopeService _dataScope;

    public SysRoleOptionsQueryTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysRole>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);

        _admin = Substitute.For<ICurrentUser>();
        _admin.IsAdmin.Returns(true);
        _normalUser = Substitute.For<ICurrentUser>();
        _normalUser.IsAdmin.Returns(false);
        _dataScope = Substitute.For<IDataScopeService>();

        var createTime = new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        _fsql.Insert(new SysRole
        {
            RoleId = SystemConstants.SuperAdminRoleId,
            RoleName = "超级管理员",
            RoleKey = SystemConstants.SuperAdminRoleKey,
            RoleSort = 1,
            DataScope = "1",
            MenuCheckStrictly = true,
            DeptCheckStrictly = true,
            Status = SystemConstants.Normal,
            Remark = null,
            CreateTime = createTime,
            UpdateTime = null,
            Version = 1
        }).ExecuteAffrows();
        _fsql.Insert(new SysRole
        {
            RoleId = NormalRoleId,
            RoleName = "普通角色",
            RoleKey = "common",
            RoleSort = 2,
            DataScope = "1",
            MenuCheckStrictly = true,
            DeptCheckStrictly = true,
            Status = SystemConstants.Normal,
            Remark = null,
            CreateTime = createTime,
            UpdateTime = null,
            Version = 1
        }).ExecuteAffrows();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 超管主体查询角色下拉应包含超管角色()
    {
        var options = await new GetSysRoleOptionsQueryHandler(_fsql, _admin, _dataScope)
            .Handle(new GetSysRoleOptionsQuery(null), default);

        Assert.Equal(2, options.Count);
        Assert.Contains(options, r => r.RoleId == SystemConstants.SuperAdminRoleId);
    }

    [Fact]
    public async Task 非超管主体查询角色下拉应剔除超管角色()
    {
        var options = await new GetSysRoleOptionsQueryHandler(_fsql, _normalUser, _dataScope)
            .Handle(new GetSysRoleOptionsQuery(null), default);

        var role = Assert.Single(options);
        Assert.Equal(NormalRoleId, role.RoleId);
        Assert.DoesNotContain(options, r => r.RoleId == SystemConstants.SuperAdminRoleId);
    }

    [Fact]
    public async Task 授权回显对非超管目标应剔除超管角色()
    {
        var roles = await UserQueries.LoadAllRolesAsync(
            new ReadScope(_fsql, _admin, _dataScope), NormalUserId, default);

        var role = Assert.Single(roles);
        Assert.Equal(NormalRoleId, role.RoleId);
    }

    [Fact]
    public async Task 授权回显对超管目标应保留超管角色()
    {
        var roles = await UserQueries.LoadAllRolesAsync(
            new ReadScope(_fsql, _admin, _dataScope), SystemConstants.SuperAdminUserId, default);

        Assert.Equal(2, roles.Count);
        Assert.Contains(roles, r => r.RoleId == SystemConstants.SuperAdminRoleId);
    }
}
