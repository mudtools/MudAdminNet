namespace MudAdmin.Api.Contracts.Ai;

/// <summary>MCP 服务视图；请求头只回名称，不回明文。</summary>
public sealed class SysAiMcpServerVo
{
    public long Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Endpoint { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string Status { get; set; } = string.Empty;

    public IReadOnlyList<string> HeaderNames { get; set; } = [];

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

    public IReadOnlyDictionary<string, string>? Headers { get; set; }

    public bool ClearHeaders { get; set; }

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

    public IReadOnlyDictionary<string, string>? Headers { get; set; }
}

/// <summary>MCP 服务连通性探针结果。</summary>
public sealed class SysAiMcpServerProbeVo
{
    public bool Connected { get; set; }

    public string? ServerName { get; set; }

    public string? ServerVersion { get; set; }

    public int ToolCount { get; set; }

    public string? ErrorMessage { get; set; }
}

/// <summary>MCP 服务批量删除版本载荷。</summary>
public sealed class SysAiMcpServerDeleteBo
{
    public int[] Versions { get; set; } = [];
}
