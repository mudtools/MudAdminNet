namespace MudAdmin.SharedKernel.Options;

/// <summary>Redis 连接配置（对应源 redis 配置）</summary>
public sealed class RedisOptions
{
    /// <summary>
    /// 连接串（host:port[,host:port],password=...）。
    /// 默认留空表示"尚未配置"：首次安装前不能假设本机有可用 Redis，否则会用假连接串触发连接失败。
    /// 由安装向导写入 appsettings.Install.json，或由部署侧通过 Redis:Configuration / 环境变量注入。
    /// </summary>
    public string Configuration { get; set; } = string.Empty;

    /// <summary>是否已配置连接串（首次安装完成前为 false，缓存与推送能力按降级处理）</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Configuration);

    /// <summary>数据库编号</summary>
    public int Database { get; set; }

    /// <summary>监控键枚举安全上限（在线列表/缓存键列表共用，超限截断，避免大库全量 SCAN 拖垮请求）</summary>
    public int MonitorScanMaxKeys { get; set; } = 2000;
}
