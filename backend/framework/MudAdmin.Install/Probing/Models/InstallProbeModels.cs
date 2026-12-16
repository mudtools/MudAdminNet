namespace MudAdmin.Install;

/// <summary>数据库连接规格（规范化后）。</summary>
public sealed record DbSpec(string Provider, string Host, int Port, string Database, string UserName,
    string Password, bool AutoCreate)
{
    /// <summary>是否为 SQLite 文件库（Database 为绝对文件路径）。</summary>
    public bool IsSqlite => string.Equals(Provider, "sqlite", StringComparison.OrdinalIgnoreCase);

    /// <summary>是否为 Oracle（Database 为服务名/Schema，需提前创建）。</summary>
    public bool IsOracle => string.Equals(Provider, "oracle", StringComparison.OrdinalIgnoreCase);
}

/// <summary>缓存连接规格（规范化后）。</summary>
public sealed record RedisSpec(string Host, int Port, string? Password, int Database);

/// <summary>管理员规格（规范化后）。</summary>
public sealed record AdminSpec(string UserName, string NickName, string Password, string? Email);

/// <summary>部署配置中已写入的连接（数据库 + 缓存）。</summary>
public sealed record ConfiguredConnection(DbSpec Database, RedisSpec Redis);

/// <summary>向量存储配置（规范化后）；密钥字段只用于连接与落盘，不进日志与报告。</summary>
public sealed record VectorStoreSpec(string Provider, string PgVectorConnectionString, string QdrantEndpoint,
    string? QdrantApiKey);

/// <summary>数据库探测结果（对外只暴露中文提示，技术细节只写日志）。</summary>
public sealed record DatabaseProbeResult(bool Success, string Message, string? Detail, string? Advice,
    string? Category = null, string? Version = null, bool Installed = false, int TableCount = 0);

/// <summary>pgvector 扩展检测结论（只读查询目标库）。</summary>
public sealed record VectorExtensionInfo(bool Detected, string? Version, bool Available, string? AvailableVersion,
    int VectorColumnCount);

/// <summary>向量存储探测结果（徽标信息用于向导展示主库 pgvector 状态）。</summary>
public sealed record VectorStoreProbeResult(bool Success, string Message, string? Detail, string? Advice,
    string Provider, bool ExtensionDetected, string? ExtensionVersion);

/// <summary>安装步骤失败（携带面向客户的原因与建议）。</summary>
public sealed class InstallStepException : Exception
{
    public InstallStepException(string category, string message, string? advice, Exception? inner = null)
        : base(message, inner)
    {
        Category = category;
        Advice = advice;
    }

    /// <summary>失败分类：validation / data / auth / network / conflict / verify / vector / internal。</summary>
    public string Category { get; }

    /// <summary>面向非技术客户的处理建议。</summary>
    public string? Advice { get; }

    /// <summary>失败发生的步骤键（由执行编排回填）。</summary>
    public string StepKey { get; set; } = string.Empty;
}
