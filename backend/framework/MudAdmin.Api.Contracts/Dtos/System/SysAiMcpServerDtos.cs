namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>MCP 服务视图；请求头只回名称，不回明文。</summary>
public sealed class SysAiMcpServerVo
{
    public long Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Endpoint { get; set; } = string.Empty;

    /// <summary>传输类型（auto/streamable_http/sse/stdio）</summary>
    public string TransportType { get; set; } = "auto";

    /// <summary>stdio 启动命令（非 stdio 为空）</summary>
    public string? Command { get; set; }

    /// <summary>stdio 启动参数</summary>
    public IReadOnlyList<string> Arguments { get; set; } = [];

    /// <summary>stdio 环境变量名称（不回值）</summary>
    public IReadOnlyList<string> EnvironmentNames { get; set; } = [];

    public string? Description { get; set; }

    public string Status { get; set; } = string.Empty;

    public IReadOnlyList<string> HeaderNames { get; set; } = [];

    /// <summary>勾选的外部工具名（空 = 全量暴露，兼容现状）</summary>
    public IReadOnlyList<string> EnabledTools { get; set; } = [];

    public int? Version { get; set; }

    public DateTime? CreateTime { get; set; }

    public DateTime? UpdateTime { get; set; }
}

/// <summary>MCP 服务新增/修改业务对象；Headers 为 null 表示保持，ClearHeaders 为 true 表示清空。</summary>
public sealed class SysAiMcpServerBo
{
    public long? Id { get; set; }

    public string? Name { get; set; }

    public string? Endpoint { get; set; }

    /// <summary>传输类型（auto/streamable_http/sse/stdio；null = 不改）</summary>
    public string? TransportType { get; set; }

    /// <summary>stdio 启动命令（null = 不改）</summary>
    public string? Command { get; set; }

    /// <summary>stdio 启动参数（null = 不改，空数组 = 清空）</summary>
    public IReadOnlyList<string>? Arguments { get; set; }

    /// <summary>stdio 环境变量（null = 不改，空对象 = 清空；保存需启用加密）</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; set; }

    public IReadOnlyDictionary<string, string>? Headers { get; set; }

    public bool ClearHeaders { get; set; }

    /// <summary>勾选的外部工具名（null = 不改，空数组 = 全量暴露）</summary>
    public IReadOnlyList<string>? EnabledTools { get; set; }

    public string? Description { get; set; }

    public string? Status { get; set; }

    public int? Version { get; set; }
}

/// <summary>MCP 服务列表筛选器。</summary>
public sealed class SysAiMcpServerQueryBo
{
    public string? Name { get; set; }

    public string? Status { get; set; }
}

/// <summary>MCP 服务连通性探针入参。</summary>
public sealed class SysAiMcpServerProbeBo
{
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>传输类型（默认 auto）</summary>
    public string? TransportType { get; set; }

    /// <summary>stdio 启动命令</summary>
    public string? Command { get; set; }

    /// <summary>stdio 启动参数</summary>
    public IReadOnlyList<string>? Arguments { get; set; }

    /// <summary>stdio 环境变量</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; set; }

    public IReadOnlyDictionary<string, string>? Headers { get; set; }
}

/// <summary>MCP 服务连通性探针结果。</summary>
public sealed class SysAiMcpServerProbeVo
{
    public bool Connected { get; set; }

    public string? ServerName { get; set; }

    public string? ServerVersion { get; set; }

    public int ToolCount { get; set; }

    /// <summary>探测到的工具清单（供前端勾选；按服务隔离缓存）</summary>
    public IReadOnlyList<string> Tools { get; set; } = [];

    public string? ErrorMessage { get; set; }
}

/// <summary>MCP 服务批量删除版本载荷。</summary>
public sealed class SysAiMcpServerDeleteBo
{
    public int[] Versions { get; set; } = [];
}
