namespace RuoYi.SharedKernel.Options;


/// <summary>FreeSql 连接配置（对应源 dynamic-datasource；多数据源按 key 注册 IdleBus）</summary>
public sealed class FreeSqlOptions
{
    /// <summary>默认数据源 provider：mysql/sqlserver/postgresql/oracle/sqlite</summary>
    public string Provider { get; set; } = "mysql";

    /// <summary>默认连接串</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>从库（只读）连接串，选配</summary>
    public string? SlaveConnectionString { get; set; }

    /// <summary>
    /// 是否按显式实体映射自动同步表结构（默认开启，DDL 由各数据库 Provider 生成）。
    /// 仅供离线元数据测试等无库场景关闭；生产应保持开启。
    /// </summary>
    public bool AutoSyncStructure { get; set; } = true;
}