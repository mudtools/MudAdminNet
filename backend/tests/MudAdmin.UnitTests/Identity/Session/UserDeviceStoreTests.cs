using Microsoft.Data.Sqlite;

using FreeSql;

using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;

namespace MudAdmin.UnitTests.Identity.Session;

public sealed class UserDeviceStoreTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_device_{Guid.NewGuid():N}.db");
    private IFreeSql _fsql = null!;
    private SysUserDeviceStore _store = null!;

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}").Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysUserDevice>();
        _store = new SysUserDeviceStore(_fsql);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _fsql.Dispose();
        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库被占用时交由系统清理
        }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task 同一用户设备重复登记应覆盖而不是新增()
    {
        await _store.SaveAsync(Device(100, "a", "old"), CancellationToken.None);
        await _store.SaveAsync(Device(100, "a", "new"), CancellationToken.None);

        var rows = await _fsql.Select<SysUserDevice>().ToListAsync();
        var row = Assert.Single(rows);
        Assert.Equal("new", row.PushToken);
    }

    [Fact]
    public async Task 旧令牌条件注销不得删除后来登记的新令牌()
    {
        await _store.SaveAsync(Device(100, "a", "new"), CancellationToken.None);

        await _store.DeleteAsync(100, "a", "old", CancellationToken.None);

        Assert.Single(await _store.ListTargetsAsync([100], CancellationToken.None));
        await _store.DeleteAsync(100, "a", "new", CancellationToken.None);
        Assert.Empty(await _store.ListTargetsAsync([100], CancellationToken.None));
    }

    [Fact]
    public async Task 推送目标应按用户隔离且广播可读取全部设备()
    {
        await _store.SaveAsync(Device(100, "a", "a"), CancellationToken.None);
        await _store.SaveAsync(Device(100, "b", "b"), CancellationToken.None);
        await _store.SaveAsync(Device(200, "a", "c"), CancellationToken.None);

        var targeted = await _store.ListTargetsAsync([100], CancellationToken.None);
        var all = await _store.ListTargetsAsync(null, CancellationToken.None);

        Assert.Equal(2, targeted.Count);
        Assert.All(targeted, item => Assert.Equal(100, item.UserId));
        Assert.Equal(3, all.Count);
    }

    private static SysUserDevice Device(long userId, string deviceId, string token) => new()
    {
        UserId = userId,
        DeviceId = deviceId,
        ClientId = "mud-app-2026",
        Platform = "android",
        PushToken = token,
        LastActiveAt = new DateTime(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc)
    };
}