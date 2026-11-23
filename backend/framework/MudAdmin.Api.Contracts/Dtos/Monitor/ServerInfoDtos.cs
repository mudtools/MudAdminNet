namespace MudAdmin.Api.Contracts.Dtos.Monitor;

/// <summary>
/// 服务节点运行信息（GET /monitor/server/info）：只读观测，不承载 APM/链路追踪语义。
/// 指标按运行时 / 进程 / CPU / 磁盘 / 依赖健康分区，前端按区渲染。
/// </summary>
public sealed class ServerInfoVo
{
    /// <summary>运行时信息（版本/系统/启动时长）</summary>
    public ServerRuntimeVo Runtime { get; set; } = new();

    /// <summary>进程资源占用</summary>
    public ServerProcessVo Process { get; set; } = new();

    /// <summary>CPU 占用</summary>
    public ServerCpuVo Cpu { get; set; } = new();

    /// <summary>磁盘挂载点使用率</summary>
    public IReadOnlyList<ServerDiskVo> Disks { get; set; } = [];

    /// <summary>就绪依赖健康摘要（DB/Redis/MQTT/RabbitMQ）</summary>
    public IReadOnlyList<ServerDependencyVo> Dependencies { get; set; } = [];

    /// <summary>采集时间（UTC）</summary>
    public DateTimeOffset CollectedAt { get; set; }
}

/// <summary>运行时信息</summary>
public sealed class ServerRuntimeVo
{
    /// <summary>机器名</summary>
    public string? MachineName { get; set; }

    /// <summary>.NET 运行时版本</summary>
    public string? FrameworkDescription { get; set; }

    /// <summary>操作系统描述</summary>
    public string? OsDescription { get; set; }

    /// <summary>操作系统架构</summary>
    public string? OsArchitecture { get; set; }

    /// <summary>进程架构</summary>
    public string? ProcessArchitecture { get; set; }

    /// <summary>时区标识</summary>
    public string? TimeZone { get; set; }

    /// <summary>进程已运行秒数</summary>
    public long UptimeSeconds { get; set; }
}

/// <summary>进程资源占用</summary>
public sealed class ServerProcessVo
{
    /// <summary>工作集（字节）</summary>
    public long WorkingSetBytes { get; set; }

    /// <summary>私有内存（字节）</summary>
    public long PrivateMemoryBytes { get; set; }

    /// <summary>托管堆已用（字节）</summary>
    public long ManagedHeapBytes { get; set; }

    /// <summary>线程数</summary>
    public int ThreadCount { get; set; }

    /// <summary>句柄数</summary>
    public int HandleCount { get; set; }
}

/// <summary>CPU 占用</summary>
public sealed class ServerCpuVo
{
    /// <summary>逻辑核心数</summary>
    public int ProcessorCount { get; set; }

    /// <summary>进程启动以来的平均 CPU 使用率（百分比，按全部核心归一）</summary>
    public double AverageUsagePercent { get; set; }

    /// <summary>进程累计 CPU 时间（秒）</summary>
    public double TotalProcessorTimeSeconds { get; set; }
}

/// <summary>磁盘挂载点</summary>
public sealed class ServerDiskVo
{
    /// <summary>卷标或挂载点</summary>
    public string? Name { get; set; }

    /// <summary>驱动器类型（Fixed/Network/...）</summary>
    public string? DriveType { get; set; }

    /// <summary>文件系统格式</summary>
    public string? Format { get; set; }

    /// <summary>总容量（字节）</summary>
    public long TotalBytes { get; set; }

    /// <summary>可用容量（字节）</summary>
    public long FreeBytes { get; set; }

    /// <summary>已用百分比</summary>
    public double UsedPercent { get; set; }
}

/// <summary>依赖健康摘要（来自已注册的就绪探针，不新增检查项）</summary>
public sealed class ServerDependencyVo
{
    /// <summary>检查项名称（database/redis/mqtt/rabbitmq）</summary>
    public string? Name { get; set; }

    /// <summary>Healthy / Degraded / Unhealthy / Timeout / Unknown</summary>
    public string? Status { get; set; }

    /// <summary>检查项说明（不返回异常详情，避免泄露连接串等敏感信息）</summary>
    public string? Description { get; set; }

    /// <summary>检查耗时（毫秒）</summary>
    public long DurationMs { get; set; }
}
