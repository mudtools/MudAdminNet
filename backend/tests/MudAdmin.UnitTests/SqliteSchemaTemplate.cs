using System.Collections.Concurrent;

using FreeSql;

namespace MudAdmin.UnitTests;

/// <summary>
/// SQLite 表结构模板：xUnit 每个用例都会新建测试类实例，逐用例跑一遍 SyncStructure 纯属浪费
/// （实测引擎套 24 表约 0.9s/次、全量核心实体更多）。各测试类以 key 声明自己的建表动作，
/// 进程内只执行一次，用例复制独立文件，保持与原实现一致的数据隔离。
/// </summary>
internal static class SqliteSchemaTemplate
{
    private static readonly ConcurrentDictionary<string, string> Paths = new(StringComparer.Ordinal);

    public static string Get(string key, Action<IFreeSql> buildSchema)
        => Paths.GetOrAdd(key, _ => Create(key, buildSchema));

    private static string Create(string key, Action<IFreeSql> buildSchema)
    {
        var path = Path.Combine(Path.GetTempPath(), $"mudadmin_unit_{key}_schema_{Guid.NewGuid():N}.db");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteQuietly(path);

        using (var template = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={path}")
            .Build())
        {
            buildSchema(template);
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return path;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 退出期清理失败无碍测试结果
        }
    }
}
