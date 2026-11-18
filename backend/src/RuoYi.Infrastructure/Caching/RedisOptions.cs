namespace RuoYi.Infrastructure.Caching;

/// <summary>Redis 连接配置（对应源 redis 配置）</summary>
public sealed class RedisOptions
{
    /// <summary>连接串（host:port[,host:port],password=...）</summary>
    public string Configuration { get; set; } = "localhost:6379,password=";

    /// <summary>数据库编号</summary>
    public int Database { get; set; }
}
