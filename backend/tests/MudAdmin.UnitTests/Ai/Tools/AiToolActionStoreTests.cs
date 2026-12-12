using FreeSql;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Ai.Tools;

/// <summary>
/// AI 工具动作存储测试（docs/需求说明-05-AI.md §4.5，Sqlite 临时库）：
/// 归属隔离、条件确认只成功一次、过期惰性标记、取消语义与失败回退。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AiToolActionStoreTests : IDisposable
{
    private const long UserId = 11;
    private const long OtherUserId = 12;

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_ai_tool_action_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiToolActionStore _store;

    public AiToolActionStoreTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysAiToolAction>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);
        _store = new AiToolActionStore(_fsql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    private Task<long> CreateAsync(DateTime? expireTime = null, long userId = UserId)
        => _store.CreateAsync(new AiToolActionCreate("session-1", userId, "business:propose_document",
            "{\"format\":\"docx\"}", expireTime ?? DateTime.UtcNow.AddMinutes(10)));

    private async Task<SysAiToolAction?> ReloadAsync(long id)
        => await _fsql.Select<SysAiToolAction>().Where(a => a.Id == id).ToOneAsync();

    [Fact]
    public async Task 创建后仅归属用户可读取()
    {
        var id = await CreateAsync();

        var mine = await _store.FindAsync(id, UserId);
        Assert.NotNull(mine);
        Assert.Equal(AiToolActionStatus.Pending, mine!.Status);
        Assert.Equal("session-1", mine.SessionId);

        Assert.Null(await _store.FindAsync(id, OtherUserId));
    }

    [Fact]
    public async Task 确认只成功一次并置为已确认()
    {
        var id = await CreateAsync();
        var now = DateTime.UtcNow;

        Assert.True(await _store.TryConfirmAsync(id, UserId, now));
        Assert.False(await _store.TryConfirmAsync(id, UserId, now));

        var action = await ReloadAsync(id);
        Assert.Equal(AiToolActionStatus.Confirmed, action!.Status);
    }

    [Fact]
    public async Task 越权用户不能确认他人的提案()
    {
        var id = await CreateAsync();

        Assert.False(await _store.TryConfirmAsync(id, OtherUserId, DateTime.UtcNow));
        var action = await ReloadAsync(id);
        Assert.Equal(AiToolActionStatus.Pending, action!.Status);
    }

    [Fact]
    public async Task 过期提案确认失败并被标记为已过期()
    {
        var id = await CreateAsync(DateTime.UtcNow.AddMinutes(-1));

        Assert.False(await _store.TryConfirmAsync(id, UserId, DateTime.UtcNow));
        var action = await ReloadAsync(id);
        Assert.Equal(AiToolActionStatus.Expired, action!.Status);
    }

    [Fact]
    public async Task 取消后不可再确认()
    {
        var id = await CreateAsync();
        var now = DateTime.UtcNow;

        Assert.True(await _store.TryCancelAsync(id, UserId, now));
        Assert.Equal(AiToolActionStatus.Cancelled, (await ReloadAsync(id))!.Status);
        Assert.False(await _store.TryConfirmAsync(id, UserId, now));
    }

    [Fact]
    public async Task 执行失败后可回退为待确认()
    {
        var id = await CreateAsync();
        var now = DateTime.UtcNow;

        Assert.True(await _store.TryConfirmAsync(id, UserId, now));
        Assert.True(await _store.RevertToPendingAsync(id, now));
        Assert.Equal(AiToolActionStatus.Pending, (await ReloadAsync(id))!.Status);
        Assert.True(await _store.TryConfirmAsync(id, UserId, now));
    }

    [Fact]
    public async Task 批量过期只处理待确认且已过期的记录()
    {
        var expired = await CreateAsync(DateTime.UtcNow.AddMinutes(-5));
        var active = await CreateAsync(DateTime.UtcNow.AddMinutes(5));

        var affected = await _store.ExpireAsync(DateTime.UtcNow, 100);

        Assert.Equal(1, affected);
        Assert.Equal(AiToolActionStatus.Expired, (await ReloadAsync(expired))!.Status);
        Assert.Equal(AiToolActionStatus.Pending, (await ReloadAsync(active))!.Status);
    }
}
