namespace MudAdmin.Install;

/// <summary>
/// 单方言数据库探针：存在/连通/表数/安装标记一次探明；状态校正与冲突保护复用同一实现。
/// </summary>
public interface IDatabaseProbe
{
    /// <summary>该探针负责的方言标识（与 FreeSql Provider 同名，小写）。</summary>
    string Provider { get; }

    /// <summary>连接并回报版本、库是否存在、现有表数与安装标记。</summary>
    Task<DatabaseProbeResult> ProbeAsync(DbSpec database, CancellationToken cancellationToken);

    /// <summary>网络库是否仍存在；只在明确回答“不存在”时返回 false（SQLite/Oracle 无法判定，返回 true）。</summary>
    Task<bool> DatabaseExistsAsync(DbSpec database, CancellationToken cancellationToken);

    /// <summary>现有表是否全部属于本系统且均为空表（出现陌生表或任一业务数据即 false）。</summary>
    Task<bool> OnlyEmptyOwnTablesAsync(DbSpec database, CancellationToken cancellationToken);
}
