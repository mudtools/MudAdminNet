using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.ReadModels.System;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.Directories;

/// <summary>
/// 部门树共享件测试：祖先链解析、自身 + 后代展开（含 find_in_set 语义）、子树集合计算。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class DeptTreeHelperTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_dept_tree_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public DeptTreeHelperTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysDept>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    /// <summary>装载三节链：1 → 2 → 3，另有同级 4</summary>
    private async Task SeedAsync()
    {
        await _fsql.Insert(new List<SysDept>
        {
            new() { DeptId = 1, ParentId = 0, Ancestors = "0", DeptName = "一级", OrderNum = 1, Status = "0" },
            new() { DeptId = 2, ParentId = 1, Ancestors = "0,1", DeptName = "二级", OrderNum = 1, Status = "0" },
            new() { DeptId = 3, ParentId = 2, Ancestors = "0,1,2", DeptName = "三级", OrderNum = 1, Status = "0" },
            new() { DeptId = 4, ParentId = 0, Ancestors = "0", DeptName = "另一级", OrderNum = 2, Status = "0" }
        }).ExecuteAffrowsAsync();
    }

    [Fact]
    public async Task 应返回自身与全部后代()
    {
        await SeedAsync();

        var ids = await DeptTreeHelper.GetSelfAndChildIdsAsync(_fsql, 1, default);

        Assert.Equal([1, 2, 3], ids.OrderBy(id => id));
    }

    [Fact]
    public async Task 无后代时应只返回自身()
    {
        await SeedAsync();

        var ids = await DeptTreeHelper.GetSelfAndChildIdsAsync(_fsql, 4, default);

        Assert.Equal([4], ids);
    }

    [Fact]
    public void 祖先链解析应识别真后缀而非子串误配()
    {
        Assert.True(DeptTreeHelper.IsDescendant("0,1,2", "1"));
        Assert.True(DeptTreeHelper.IsDescendant("0,1,2", "2"));
        Assert.False(DeptTreeHelper.IsDescendant("0,10", "1"));
        Assert.False(DeptTreeHelper.IsDescendant(null, "1"));
        Assert.False(DeptTreeHelper.IsDescendant("", "1"));
    }

    [Fact]
    public void 子树集合计算应包含自身与后代()
    {
        var depts = new List<(long DeptId, string? Ancestors)>
        {
            (1, "0"),
            (2, "0,1"),
            (3, "0,1,2"),
            (4, "0")
        };

        var subtree = DeptTreeHelper.ResolveSubtreeIds(depts, 1);

        Assert.Equal([1, 2, 3], subtree.OrderBy(id => id));
    }

    [Fact]
    public async Task 部门树构建应对环形父子数据不产生节点且不死循环()
    {
        // 脏数据：5 的父是 6、6 的父是 5。两者均无结果集外的父，不构成根，
        // 构建既不应死循环，也不应把不可达环节点塞进结果。
        await _fsql.Insert(new List<SysDept>
        {
            new() { DeptId = 5, ParentId = 6, Ancestors = "0,6", DeptName = "环A", OrderNum = 1, Status = "0" },
            new() { DeptId = 6, ParentId = 5, Ancestors = "0,5", DeptName = "环B", OrderNum = 1, Status = "0" }
        }).ExecuteAffrowsAsync();

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(true);
        var dataScope = Substitute.For<IDataScopeService>();

        var tree = await new GetSysDeptTreeQueryHandler(_fsql, currentUser, dataScope)
            .Handle(new GetSysDeptTreeQuery(null, null, null, null, null, null), default);

        Assert.Empty(tree);
    }
}
