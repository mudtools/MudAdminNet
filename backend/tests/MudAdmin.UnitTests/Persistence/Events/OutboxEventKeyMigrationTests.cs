using FreeSql;

using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.Events;

/// <summary>
/// 发件箱历史行键迁移测试（docs/adr/0008-1.0-pilot-validation-plan.md P1，SQLite 本地库）：
/// AQN 历史行改写为稳定键、幂等重跑、未映射键不写库、载荷与其他列不受影响。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class OutboxEventKeyMigrationTests : IDisposable
{
    private const string DemoAqn =
        "MudAdmin.Modules.Demo.Domain.TestDemoValueChangedEvent, MudAdmin.Modules.Demo.Core, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";

    private const string PlatformAqn =
        "MudAdmin.Domain.System.SysClientPolicyChangedEvent, MudAdmin.Domain, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_migration_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public OutboxEventKeyMigrationTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<DomainEventOutboxEntry>();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 程序集限定名历史行应改写为稳定键并保留其他列()
    {
        var occurredAt = DateTime.UtcNow;
        InsertRow(DemoAqn, "{\"id\":7,\"oldValue\":\"a\",\"newValue\":\"b\"}", occurredAt);

        var exit = await global::MudAdmin.Tools.OutboxEventKeyMigration.RunAsync(_fsql);

        Assert.Equal(0, exit);
        var row = SingleRow();
        Assert.Equal("Demo.TestDemoValueChanged.v1", row.EventType);
        Assert.Equal(1, row.SchemaVersion);
        Assert.Contains("\"id\":7", row.Payload);
        Assert.Equal(occurredAt, row.OccurredAt);
    }

    [Fact]
    public async Task 重复执行应幂等跳过已是稳定键的行()
    {
        InsertRow(DemoAqn, "{\"id\":1}", DateTime.UtcNow);

        Assert.Equal(0, await global::MudAdmin.Tools.OutboxEventKeyMigration.RunAsync(_fsql));
        Assert.Equal(0, await global::MudAdmin.Tools.OutboxEventKeyMigration.RunAsync(_fsql));

        var row = SingleRow();
        Assert.Equal("Demo.TestDemoValueChanged.v1", row.EventType);
        Assert.Equal(1, row.SchemaVersion);
    }

    [Fact]
    public async Task 无法映射的历史键应失败且不修改任何行()
    {
        var occurredAt = DateTime.UtcNow;
        InsertRow("Missing.UnknownEvent, MissingAssembly, Version=1.0.0.0", "{}", occurredAt);

        var exit = await global::MudAdmin.Tools.OutboxEventKeyMigration.RunAsync(_fsql);

        Assert.Equal(1, exit);
        var row = SingleRow();
        Assert.StartsWith("Missing.UnknownEvent", row.EventType);
        Assert.Equal(occurredAt, row.OccurredAt);
    }

    [Fact]
    public async Task 预演模式不应修改数据()
    {
        InsertRow(DemoAqn, "{}", DateTime.UtcNow);

        var exit = await global::MudAdmin.Tools.OutboxEventKeyMigration.RunAsync(_fsql, dryRun: true);

        Assert.Equal(0, exit);
        Assert.StartsWith(DemoAqn[..DemoAqn.IndexOf(',')], SingleRow().EventType);
    }

    [Fact]
    public async Task 多键混合批次应按目标键分别改写()
    {
        InsertRow(DemoAqn, "{\"id\":1}", DateTime.UtcNow);
        InsertRow(PlatformAqn, "{\"clientIds\":[\"c1\"]}", DateTime.UtcNow);
        InsertRow("Tests.AlreadyStable.v1", "{}", DateTime.UtcNow);

        var exit = await global::MudAdmin.Tools.OutboxEventKeyMigration.RunAsync(_fsql, batchSize: 1);

        Assert.Equal(0, exit);
        var rows = _fsql.Select<DomainEventOutboxEntry>().ToList();
        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, row => row.EventType == "Demo.TestDemoValueChanged.v1" && row.SchemaVersion == 1);
        Assert.Contains(rows, row => row.EventType == "Platform.SysClientPolicyChanged.v1" && row.SchemaVersion == 1);
        Assert.Contains(rows, row => row.EventType == "Tests.AlreadyStable.v1");
    }

    private void InsertRow(string eventType, string payload, DateTime occurredAt)
        => _fsql.Insert(new DomainEventOutboxEntry
        {
            Id = SnowflakeId.NextId(),
            EventType = eventType,
            Payload = payload,
            OccurredAt = occurredAt,
            CreatedAt = occurredAt,
            Status = DomainEventOutboxEntry.Pending,
            NextAttemptAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        }).ExecuteAffrows();

    private DomainEventOutboxEntry SingleRow() => _fsql.Select<DomainEventOutboxEntry>().First()!;
}
