using System.Reflection;

using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;

namespace MudAdmin.Persistence.FreeSql.Install;

/// <summary>
/// 安装期数据库建连（组合根不直接持有 FreeSql Provider）：
/// 安装向导按用户选择的方言探测/建库/建表，配置与 Provider 留在持久化适配器内。
/// </summary>
public static class InstallDatabaseFactory
{
    /// <summary>探测实例：关闭自动同步，只用于连接/元数据查询。</summary>
    public static IFreeSql CreateProbe(string provider, string connectionString)
        => new FreeSqlBuilder()
            .UseConnectionString(ToDataType(provider), connectionString)
            .UseAutoSyncStructure(false)
            .Build();

    /// <summary>安装实例：开启自动同步，并配置核心与模块实体映射。</summary>
    public static IFreeSql CreateInstall(string provider, string connectionString, Assembly[] moduleAssemblies)
    {
        var fsql = new FreeSqlBuilder()
            .UseConnectionString(ToDataType(provider), connectionString)
            .UseAutoSyncStructure(true)
            .Build();
        fsql.ConfigureEntityMappings(
            typeof(Persistence.EntityMappings.SystemEntityMappings).Assembly,
            moduleAssemblies);
        return fsql;
    }

    private static DataType ToDataType(string provider) => provider.ToLowerInvariant() switch
    {
        "mysql" => DataType.MySql,
        "sqlserver" => DataType.SqlServer,
        "postgres" or "postgresql" => DataType.PostgreSQL,
        "oracle" => DataType.Oracle,
        "sqlite" => DataType.Sqlite,
        _ => throw new ServiceException("暂不支持该数据库类型")
    };
}