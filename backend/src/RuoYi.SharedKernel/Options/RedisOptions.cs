namespace RuoYi.SharedKernel.Options;

/// <summary>Redis 连接配置（对应源 redis 配置）</summary>
public sealed class RedisOptions
{
    /// <summary>连接串（host:port[,host:port],password=...）</summary>
    public string Configuration { get; set; } = "localhost:6379,password=";

    /// <summary>数据库编号</summary>
    public int Database { get; set; }

    /// <summary>监控键枚举安全上限（在线列表/缓存键列表共用，超限截断，避免大库全量 SCAN 拖垮请求）</summary>
    public int MonitorScanMaxKeys { get; set; } = 2000;
}
