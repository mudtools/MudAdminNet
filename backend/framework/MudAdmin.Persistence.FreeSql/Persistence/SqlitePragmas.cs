using FreeSql;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>
/// 本地 SQLite 的启动期 PRAGMA：三个后端进程（Api / JobWorker / AiWorker）共用同一个库文件时，
/// WAL 让读不阻塞写、写不阻塞读，显著降低 <c>SQLITE_BUSY: database is locked</c> 与任务触发延迟。
/// <para>
/// <c>journal_mode</c> 是**库文件属性**，一旦写入对所有连接与后续进程生效；语句本身幂等
/// （已是 WAL 时原样返回 <c>wal</c>），因此每个进程构建连接时执行一次即可。
/// 只有非 WAL 且非内存库才记警告——内存库不支持 WAL，属预期。
/// </para>
/// </summary>
internal static partial class SqlitePragmas
{
    public static void EnsureWriteAheadLog(IFreeSql fsql, ILogger logger)
    {
        try
        {
            var mode = fsql.Ado.ExecuteScalar("PRAGMA journal_mode=WAL")?.ToString();
            if (string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                Log.LogEnabled(logger);
            }
            else if (!string.Equals(mode, "memory", StringComparison.OrdinalIgnoreCase))
            {
                // 只读挂载、其它进程长事务持锁等场景会拒绝切换；不阻断启动，按默认回滚日志继续
                Log.LogSkipped(logger, mode ?? "unknown");
            }
        }
        catch (Exception ex)
        {
            Log.LogFailed(logger, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "SQLite 已启用 WAL：多进程共享同一库文件时读写不再互相阻塞")]
        public static partial void LogEnabled(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "SQLite WAL 未生效（journal_mode={Mode}）：多进程并发写入可能遇到 database is locked")]
        public static partial void LogSkipped(ILogger logger, string mode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "SQLite WAL 设置失败，按默认回滚日志模式继续")]
        public static partial void LogFailed(ILogger logger, Exception exception);
    }
}
