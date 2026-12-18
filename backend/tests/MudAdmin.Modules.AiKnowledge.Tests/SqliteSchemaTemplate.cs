using System.Collections.Concurrent;

using FreeSql;

namespace MudAdmin.Modules.AiKnowledge.Tests;

/// <summary>
/// SQLite 表结构模板：xUnit 每个用例都会新建测试类实例，逐用例跑一遍 SyncStructure 纯属浪费。
/// 各测试类以 key 声明自己的建表动作，进程内只执行一次，用例复制独立文件，保持数据隔离。
/// </summary>
internal static class SqliteSchemaTemplate
{
    private static readonly ConcurrentDictionary<string, string> Paths = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> AsyncPaths =
        new(StringComparer.Ordinal);

    public static string Get(string? key, Action<IFreeSql> buildSchema)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Paths.GetOrAdd(key, _ => Create(key, buildSchema));
    }

    /// <summary>异步版：建表动作含种子写入时使用；同一 key 的建表任务只执行一次。</summary>
    public static Task<string> GetAsync(string? key, Func<IFreeSql, Task> buildSchema)
    {
        ArgumentNullException.ThrowIfNull(key);
        return AsyncPaths.GetOrAdd(key, k => new Lazy<Task<string>>(() => CreateAsync(k, buildSchema))).Value;
    }

    private static string Create(string key, Action<IFreeSql> buildSchema)
    {
        var path = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_k_{key}_schema_{Guid.NewGuid():N}.db");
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

    private static async Task<string> CreateAsync(string key, Func<IFreeSql, Task> buildSchema)
    {
        var path = Path.Combine(Path.GetTempPath(), $"mudadmin_ai_k_{key}_schema_{Guid.NewGuid():N}.db");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteQuietly(path);

        using (var template = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={path}")
            .Build())
        {
            await buildSchema(template);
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
