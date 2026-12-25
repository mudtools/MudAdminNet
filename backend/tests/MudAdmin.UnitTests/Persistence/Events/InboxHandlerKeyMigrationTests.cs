using FreeSql;

using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;

namespace MudAdmin.UnitTests.Persistence.Events;

/// <summary>
/// 收件箱历史行稳定键迁移测试（docs/adr/0009-1.0-additional-advance-plan.md P8，SQLite 本地库）：
/// 类型全名历史行改写为 [InboxHandler] 稳定键、幂等重跑、未映射键不写库、预演不写库、
/// 新旧形态并存时按重复记录合并删除而非主键冲突。
/// </summary>
public sealed class InboxHandlerKeyMigrationTests : IDisposable
{
    private const string DocumentPurgedFullName =
        "MudAdmin.Modules.DocumentLibrary.EventHandlers.DocumentPurgedNotificationHandler";

    private const string IndexRequestFullName =
        "MudAdmin.Modules.AiKnowledge.Events.AiKnowledgeIndexRequestHandler";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_inbox_migration_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public InboxHandlerKeyMigrationTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<EventInboxEntry>();
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 类型全名历史行应改写为稳定键并保留其他列()
    {
        var processedAt = DateTime.UtcNow;
        InsertRow(1001, DocumentPurgedFullName, processedAt);

        var exit = await global::MudAdmin.Tools.InboxHandlerKeyMigration.RunAsync(_fsql);

        Assert.Equal(0, exit);
        var row = SingleRow();
        Assert.Equal(1001, row.MessageId);
        Assert.Equal("DocumentLibrary.DocumentPurged.v1", row.HandlerName);
        Assert.Equal(processedAt, row.ProcessedAt);
    }

    [Fact]
    public async Task 重复执行应幂等跳过已是稳定键的行()
    {
        InsertRow(1002, DocumentPurgedFullName, DateTime.UtcNow);

        Assert.Equal(0, await global::MudAdmin.Tools.InboxHandlerKeyMigration.RunAsync(_fsql));
        Assert.Equal(0, await global::MudAdmin.Tools.InboxHandlerKeyMigration.RunAsync(_fsql));

        var row = SingleRow();
        Assert.Equal("DocumentLibrary.DocumentPurged.v1", row.HandlerName);
    }

    [Fact]
    public async Task 无法映射的历史键应失败且不修改任何行()
    {
        InsertRow(1003, "Missing.UnknownHandler, MissingAssembly, Version=1.0.0.0", DateTime.UtcNow);

        var exit = await global::MudAdmin.Tools.InboxHandlerKeyMigration.RunAsync(_fsql);

        Assert.Equal(1, exit);
        Assert.StartsWith("Missing.UnknownHandler", SingleRow().HandlerName);
    }

    [Fact]
    public async Task 预演模式不应修改数据()
    {
        InsertRow(1004, DocumentPurgedFullName, DateTime.UtcNow);

        var exit = await global::MudAdmin.Tools.InboxHandlerKeyMigration.RunAsync(_fsql, dryRun: true);

        Assert.Equal(0, exit);
        Assert.Equal(DocumentPurgedFullName, SingleRow().HandlerName);
    }

    [Fact]
    public async Task 新旧形态并存的同一消息应合并删除历史行()
    {
        InsertRow(1005, "AiKnowledge.IndexRequest.v1", DateTime.UtcNow);
        InsertRow(1005, IndexRequestFullName, DateTime.UtcNow.AddMinutes(-1));

        var exit = await global::MudAdmin.Tools.InboxHandlerKeyMigration.RunAsync(_fsql);

        Assert.Equal(0, exit);
        var row = SingleRow();
        Assert.Equal(1005, row.MessageId);
        Assert.Equal("AiKnowledge.IndexRequest.v1", row.HandlerName);
    }

    [Fact]
    public async Task 多处理器混合批次应按各自稳定键改写()
    {
        InsertRow(1006, DocumentPurgedFullName, DateTime.UtcNow);
        InsertRow(1007, IndexRequestFullName, DateTime.UtcNow);
        InsertRow(1008, "Demo.ValueChanged.v1", DateTime.UtcNow);

        var exit = await global::MudAdmin.Tools.InboxHandlerKeyMigration.RunAsync(_fsql);

        Assert.Equal(0, exit);
        var rows = _fsql.Select<EventInboxEntry>().ToList();
        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, row => row.MessageId == 1006 && row.HandlerName == "DocumentLibrary.DocumentPurged.v1");
        Assert.Contains(rows, row => row.MessageId == 1007 && row.HandlerName == "AiKnowledge.IndexRequest.v1");
        Assert.Contains(rows, row => row.MessageId == 1008 && row.HandlerName == "Demo.ValueChanged.v1");
    }

    private void InsertRow(long messageId, string handlerName, DateTime processedAt)
        => _fsql.Insert(new EventInboxEntry
        {
            MessageId = messageId,
            HandlerName = handlerName,
            ProcessedAt = processedAt
        }).ExecuteAffrows();

    private EventInboxEntry SingleRow() => _fsql.Select<EventInboxEntry>().First()!;
}
