using FreeSql;

// 收件箱历史行稳定键迁移工具（docs/adr/0009-1.0-additional-advance-plan.md P8，项目未发布，一步到位）：
// 把历史遗留的类型全名（FullName）处理器键改写为 [InboxHandler] 稳定逻辑键 {Scope}.{HandlerName}.v{SchemaVersion}。
// 用法：dotnet run --project tools/InboxHandlerKeyMigration -- --provider mysql --connection "<连接串>" [--dry-run]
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

    return await MudAdmin.Tools.InboxHandlerKeyMigration.RunAsync(fsql, options.DryRun);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"迁移失败：{ex.Message}");
    return 2;
}

internal sealed record CliOptions(DataType DataType, string ConnectionString, bool DryRun)
{
    public static CliOptions? Parse(string[] args)
    {
        var provider = "mysql";
        string? connection = null;
        var dryRun = false;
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
        return dataType is null || string.IsNullOrWhiteSpace(connection)
            ? null
            : new CliOptions(dataType.Value, connection, dryRun);
    }

    public static void PrintUsage()
    {
        Console.WriteLine("用法：InboxHandlerKeyMigration --provider <mysql|sqlserver|postgresql|oracle|sqlite> --connection <连接串> [--dry-run]");
        Console.WriteLine("作用：把 sys_event_inbox.handler_name 的类型全名历史值改写为 [InboxHandler] 稳定键；");
        Console.WriteLine("      已是稳定键的行跳过，可重复执行。默认实际写库，--dry-run 只预览。");
    }
}
