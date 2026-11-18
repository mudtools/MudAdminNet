namespace RuoYi.SharedKernel.Options;


/// <summary>FreeSql 连接配置（对应源 dynamic-datasource；多数据源按 key 注册 IdleBus）</summary>
public sealed class FreeSqlOptions
{
    /// <summary>默认数据源 provider：mysql/sqlserver/postgresql/oracle</summary>
    public string Provider { get; set; } = "mysql";

    /// <summary>默认连接串</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>从库（只读）连接串，选配</summary>
    public string? SlaveConnectionString { get; set; }
}