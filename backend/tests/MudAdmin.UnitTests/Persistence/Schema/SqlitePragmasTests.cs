using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Persistence.FreeSql.Persistence;

namespace MudAdmin.UnitTests.Persistence.Schema;

/// <summary>
/// 本地 SQLite 的启动期 PRAGMA：多进程（Api / JobWorker / AiWorker）共用同一个库文件时启用 WAL；
/// 断言"生效 + 幂等"——重复执行不得报错，也不得把模式改回去。
/// </summary>
public sealed class SqlitePragmasTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-wal-{Guid.NewGuid():N}.db");

    [Fact]
    public void SQLite应启用WAL且重复执行保持幂等()
    {
        using var fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();

        SqlitePragmas.EnsureWriteAheadLog(fsql, NullLogger.Instance);
        Assert.Equal("wal", ReadJournalMode(fsql), ignoreCase: true);

        SqlitePragmas.EnsureWriteAheadLog(fsql, NullLogger.Instance);
        Assert.Equal("wal", ReadJournalMode(fsql), ignoreCase: true);
    }

    private static string? ReadJournalMode(IFreeSql fsql)
        => fsql.Ado.ExecuteScalar("PRAGMA journal_mode")?.ToString();

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
