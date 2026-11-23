namespace RuoYi.Infrastructure.Integration.IpLocation;

/// <summary>
/// IP 地理解析配置（对应源 RegionUtils 的 xdb 地址库与缓存策略）。
/// xdb 数据文件与源端同源（ip2region_v4.xdb），随宿主输出目录发布；
/// 文件缺失或加载失败时降级为"未知"，不阻断启动与登录。
/// </summary>
public sealed class IpLocationOptions
{
    /// <summary>是否启用 xdb 查询（关闭后仅做内网/非法地址分类）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>xdb 文件路径；相对路径以宿主输出目录（AppContext.BaseDirectory）为基准</summary>
    public string XdbPath { get; set; } = "ip2region_v4.xdb";

    /// <summary>缓存策略：Content（全量入内存）/ VectorIndex（向量索引）/ File（纯文件）；对应 IP2Region.Net CachePolicy</summary>
    public string CachePolicy { get; set; } = "Content";

    /// <summary>地址库查不到时的文案（源 UNKNOWN_ADDRESS）</summary>
    public string UnknownAddress { get; set; } = "未知";

    /// <summary>非法 IP 文案（源 UNKNOWN_IP）</summary>
    public string UnknownIp { get; set; } = "XX XX";

    /// <summary>内网 IP 文案（源 LOCAL_ADDRESS）</summary>
    public string LocalAddress { get; set; } = "内网IP";
}