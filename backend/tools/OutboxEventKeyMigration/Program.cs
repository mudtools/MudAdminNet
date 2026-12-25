using FreeSql;

// 发件箱历史行键迁移工具（docs/adr/0008-1.0-pilot-validation-plan.md P1，项目未发布，一步到位）：
// 把历史遗留的程序集限定名（AQN）事件类型改写为稳定逻辑键 {Context}.{EventName}.v{SchemaVersion}，
// 并补齐 schema_version；已是稳定键的行跳过（幂等），只改 event_type / schema_version 两列。
// 用法：dotnet run --project tools/OutboxEventKeyMigration -- --provider mysql --connection "<连接串>" [--dry-run] [--batch-size 200]
// 退出码：0 完成（或空库无行）；1 存在无法映射的历史键（未做任何写操作）；2 参数/连接错误。

var options = CliOptions.Parse(args);
if (options is null)
{
    CliOptions.PrintUsage();
    return 2;
}

try
{
    using var fsql = new FreeSqlBuilder()
        .UseConnectionString(options.DataType, options.ConnectionString)
        .UseAutoSyncStructure(false)
        .Build();

    return await MudAdmin.Tools.OutboxEventKeyMigration.RunAsync(fsql, options.DryRun, options.BatchSize);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"迁移失败：{ex.Message}");
    return 2;
}

internal sealed record CliOptions(DataType DataType, string ConnectionString, bool DryRun, int BatchSize)
{
    public static CliOptions? Parse(string[] args)
    {
        var provider = "mysql";
        string? connection = null;
        var dryRun = false;
        var batchSize = 200;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--provider" when index + 1 < args.Length:
                    provider = args[++index];
                    break;
                case "--connection" when index + 1 < args.Length:
                    connection = args[++index];
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--batch-size" when index + 1 < args.Length && int.TryParse(args[index + 1], out var size):
                    batchSize = size;
                    index++;
                    break;
                default:
                    return null;
            }
        }

        var dataType = provider.ToLowerInvariant() switch
        {
            "mysql" => DataType.MySql,
            "sqlserver" => DataType.SqlServer,
            "postgresql" => DataType.PostgreSQL,
            "oracle" => DataType.Oracle,
            "sqlite" => DataType.Sqlite,
            _ => (DataType?)null
        };
        return dataType is null || string.IsNullOrWhiteSpace(connection) || batchSize <= 0
            ? null
            : new CliOptions(dataType.Value, connection, dryRun, batchSize);
    }

    public static void PrintUsage()
    {
        Console.WriteLine("用法：OutboxEventKeyMigration --provider <mysql|sqlserver|postgresql|oracle|sqlite> --connection <连接串> [--dry-run] [--batch-size 200]");
        Console.WriteLine("作用：把发件箱 event_type 的程序集限定名历史值改写为稳定逻辑键，并写入 schema_version；");
        Console.WriteLine("      已是稳定键的行跳过，可重复执行。默认实际写库，--dry-run 只预览。");
    }
}
