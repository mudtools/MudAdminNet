using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.ReadModels;

/// <summary>
/// 用户读侧统一投影/统一筛选回归（docs/需求说明-01-系统基础设施.md）：
/// 同一用户经分页、导出、下拉三条路径返回的核心字段必须一致，防止各写一份投影导致漏改。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class SysUserProjectionTests : IDisposable
{
    private const long UserId = 1001;
    private const long DeptId = 2001;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_user_projection_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly ICurrentUser _currentUser;
    private readonly IDataScopeService _dataScope;

    public SysUserProjectionTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysUser>();
        _fsql.CodeFirst.SyncStructure<SysDept>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);

        _currentUser = Substitute.For<ICurrentUser>();
        _currentUser.IsAdmin.Returns(true);
        _dataScope = Substitute.For<IDataScopeService>();

        _fsql.Insert(new SysDept
        {
            DeptId = DeptId, ParentId = 0, Ancestors = "0", DeptName = "研发部", OrderNum = 1,
            Status = SystemConstants.Normal
        }).ExecuteAffrows();
        _fsql.Insert(new SysUser
        {
            UserId = UserId, UserName = "alice", NickName = "爱丽丝", DeptId = DeptId,
            ManagerId = null, UserType = "sys_user", Email = "alice@example.com",
            PhoneNumber = "13800000000", Gender = "0", Avatar = null, Status = SystemConstants.Normal,
            LoginIp = "127.0.0.1", LoginDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Remark = "备注", CreateTime = new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            UpdateTime = null, Version = 1
        }).ExecuteAffrows();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 同一用户经列表_导出_下拉的核心字段应一致()
    {
        var page = await new GetSysUserPageQueryHandler(_fsql, _currentUser, _dataScope)
            .Handle(new GetSysUserPageQuery(new PageQuery { PageNum = 1, PageSize = 10 },
                UserId: null, UserIds: null, UserName: null, NickName: null, Status: null,
                PhoneNumber: null, ExcludeUserIds: null, DeptId: DeptId, BeginTime: null, EndTime: null,
                Keyword: "ali"), default);

        var export = await new GetSysUserExportQueryHandler(_fsql, _currentUser, _dataScope)
            .Handle(new GetSysUserExportQuery(new SysUserFilter(
                UserId: null, UserIds: null, UserName: null, NickName: null, Status: null,
                PhoneNumber: null, ExcludeUserIds: null, DeptId: DeptId, BeginTime: null, EndTime: null,
                Keyword: "ali")), default);

        var options = await new GetSysUserOptionsQueryHandler(_fsql, _currentUser, _dataScope)
            .Handle(new GetSysUserOptionsQuery(null, DeptId), default);

        Assert.Single(page.Rows);
        Assert.Single(export);
        var expected = Assert.Single(options);
        var actual = page.Rows.First();

        Assert.Equal(expected.UserId, actual.UserId);
        Assert.Equal(expected.UserName, actual.UserName);
        Assert.Equal(expected.NickName, actual.NickName);
        Assert.Equal(expected.Email, actual.Email);
        Assert.Equal(expected.PhoneNumber, actual.PhoneNumber);
        Assert.Equal(expected.Gender, actual.Gender);
        Assert.Equal(expected.Status, actual.Status);
        Assert.Equal(expected.DeptId, actual.DeptId);
        Assert.Equal(expected.CreateTime, actual.CreateTime);
        Assert.Equal(1, actual.Version);

        // 导出与列表共用筛选组装器：同一 keyword + deptId 下命中同一用户
        var exported = export[0];
        Assert.Equal(actual.UserId, exported.UserId);
        Assert.Equal(actual.UserName, exported.UserName);
        Assert.Equal(actual.NickName, exported.NickName);
        Assert.Equal(actual.Email, exported.Email);
        Assert.Equal(actual.PhoneNumber, exported.PhoneNumber);
        Assert.Equal(actual.Gender, exported.Gender);
        Assert.Equal(actual.Status, exported.Status);
        Assert.Equal("研发部", exported.DeptName);
    }

    [Fact]
    public async Task 列表关键词筛选应收窄结果集()
    {
        var miss = await new GetSysUserPageQueryHandler(_fsql, _currentUser, _dataScope)
            .Handle(new GetSysUserPageQuery(new PageQuery { PageNum = 1, PageSize = 10 },
                UserId: null, UserIds: null, UserName: null, NickName: null, Status: null,
                PhoneNumber: null, ExcludeUserIds: null, DeptId: null, BeginTime: null, EndTime: null,
                Keyword: "不存在的用户"), default);

        var hit = await new GetSysUserPageQueryHandler(_fsql, _currentUser, _dataScope)
            .Handle(new GetSysUserPageQuery(new PageQuery { PageNum = 1, PageSize = 10 },
                UserId: null, UserIds: null, UserName: null, NickName: null, Status: null,
                PhoneNumber: null, ExcludeUserIds: null, DeptId: null, BeginTime: null, EndTime: null,
                Keyword: "爱丽丝"), default);

        Assert.Empty(miss.Rows);
        Assert.Single(hit.Rows);
    }
}
