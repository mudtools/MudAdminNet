using System.Globalization;

using IP2Region.Net.XDB;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace RuoYi.Infrastructure.Integration.IpLocation;

/// <summary>
/// 基于 ip2region xdb 离线库的查询实现（对应源 RegionUtils 的 BufferCache 策略）：
/// 单例注册；xdb 文件在首次查询时延迟加载，缺失/损坏只记录一次警告并降级（返回 null）。
/// 源端把整个 xdb 读入内存（BufferCache），本端默认同为 Content 策略，可经配置切换为低内存策略。
/// </summary>
public sealed partial class Ip2RegionFileSearcher : IIpRegionSearcher, IDisposable
{
    private readonly ILogger<Ip2RegionFileSearcher> _logger;
    private readonly IpLocationOptions _options;
    private readonly Lazy<Searcher?> _searcher;

    public Ip2RegionFileSearcher(IOptions<IpLocationOptions> options, ILogger<Ip2RegionFileSearcher> logger)
    {
        _options = options.Value;
        _logger = logger;
        _searcher = new Lazy<Searcher?>(CreateSearcher, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>无日志场景（单测/工具）用构造</summary>
    public Ip2RegionFileSearcher(IOptions<IpLocationOptions> options)
        : this(options, NullLogger<Ip2RegionFileSearcher>.Instance)
    {
    }

    public string? Search(string ip)
    {
        var searcher = _searcher.Value;
        return searcher is null ? null : searcher.Search(ip);
    }

    public void Dispose()
    {
        if (_searcher.IsValueCreated)
        {
            _searcher.Value?.Dispose();
        }
    }

    private Searcher? CreateSearcher()
    {
        if (!_options.Enabled)
        {
            return null;
        }

        var path = ResolveXdbPath(_options.XdbPath);
        if (path is null)
        {
            Log.LogWarning1(_logger, _options.XdbPath);
            return null;
        }

        try
        {
            return new Searcher(ParseCachePolicy(_options.CachePolicy), path);
        }
        catch (Exception ex)
        {
            Log.LogWarning2(_logger, ex, path);
            return null;
        }
    }

    /// <summary>解析 xdb 路径：绝对路径原样使用；相对路径依次尝试宿主输出目录与当前工作目录</summary>
    private static string? ResolveXdbPath(string configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        if (Path.IsPathRooted(configured))
        {
            return File.Exists(configured) ? configured : null;
        }

        foreach (var root in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var candidate = Path.Combine(root, configured);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static CachePolicy ParseCachePolicy(string value)
        => value?.Trim().ToUpper(CultureInfo.InvariantCulture) switch
        {
            "VECTORINDEX" => CachePolicy.VectorIndex,
            "FILE" => CachePolicy.File,
            _ => CachePolicy.Content
        };

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "未找到 ip2region 地址库文件 {XdbPath}，IP 归属地统一降级为未知（可从源端 resources 复制该文件到宿主输出目录）")]
        public static partial void LogWarning1(ILogger logger, string xdbPath);

        [LoggerMessage(Level = LogLevel.Warning, Message = "ip2region 地址库加载失败（{XdbPath}），IP 归属地统一降级为未知")]
        public static partial void LogWarning2(ILogger logger, Exception exception, string xdbPath);

    }
}