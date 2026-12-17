namespace MudAdmin.Install;

/// <summary>向量存储探针端口（BuiltIn 无外部依赖，由探测服务直接处理，不需要实现类）。</summary>
public interface IVectorStoreProbe
{
    /// <summary>该探针负责的提供程序标识。</summary>
    string Provider { get; }

    /// <summary>校验目标连接可用并回报版本/扩展状态。</summary>
    Task<VectorStoreProbeResult> ProbeAsync(VectorStoreSpec vectorStore, CancellationToken cancellationToken);

    /// <summary>在系统主库上检测 pgvector 扩展（非 PostgreSQL 返回 null），供向导展示徽标。</summary>
    Task<VectorExtensionInfo?> DetectExtensionAsync(DbSpec database, CancellationToken cancellationToken);
}
