namespace MudAdmin.Api.Contracts.Dtos.Monitor;

/// <summary>缓存监控信息（info / dbSize / commandStats）</summary>
public class CacheListInfoVo
{
    /// <summary>Redis INFO（扁平化键值）</summary>
    public IReadOnlyDictionary<string, string> Info { get; set; } = new Dictionary<string, string>();

    /// <summary>当前库键总数</summary>
    public long DbSize { get; set; }

    /// <summary>命令统计（name / value）</summary>
    public IReadOnlyList<CacheCommandStatVo> CommandStats { get; set; } = [];
}

/// <summary>缓存名称项（cacheName/remark）</summary>
public class CacheNameVo
{
    /// <summary>缓存名称</summary>
    public string? CacheName { get; set; }

    /// <summary>说明</summary>
    public string? Remark { get; set; }
}

/// <summary>缓存键值详情（cacheName/cacheKey/cacheValue）</summary>
public class CacheInfoVo
{
    /// <summary>缓存名称</summary>
    public string? CacheName { get; set; }

    /// <summary>缓存键</summary>
    public string? CacheKey { get; set; }

    /// <summary>缓存值（字符串直出；集合/哈希按成员逐行）</summary>
    public string? CacheValue { get; set; }
}

/// <summary>命令统计项</summary>
public class CacheCommandStatVo
{
    /// <summary>命令名</summary>
    public string? Name { get; set; }

    /// <summary>调用次数</summary>
    public string? Value { get; set; }
}
