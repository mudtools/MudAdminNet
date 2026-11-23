namespace MudAdmin.Infrastructure.Abstractions.Translation;

/// <summary>
/// 字段翻译缓存配置（配置节 <c>Translation:Cache</c>）。
/// 一致性策略：短 TTL + 负缓存，不做精确失效；关闭开关后回到“每次响应一次批量查询”的行为。
/// </summary>
public sealed class TranslationCacheOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Translation:Cache";

    /// <summary>是否启用 ID 型翻译缓存（默认启用；故障时自动降级为直查，不阻断响应）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>正缓存存活秒数（改名/改部门名的最坏可见延迟）</summary>
    public int TtlSeconds { get; set; } = 60;

    /// <summary>负缓存存活秒数（已删除 ID 不再每次触发查询）</summary>
    public int NegativeTtlSeconds { get; set; } = 30;

    /// <summary>单批键数上限（Redis 批量读写与数据库 IN 查询共用）</summary>
    public int ChunkSize { get; set; } = 500;
}

/// <summary>
/// 翻译缓存条目：<see cref="Text"/> 为 null 表示“已确认不存在”（负缓存）。
/// 不直接缓存空字符串——缓存实现把空串视为未命中。
/// </summary>
public sealed record TranslationCacheEntry(string? Text);
