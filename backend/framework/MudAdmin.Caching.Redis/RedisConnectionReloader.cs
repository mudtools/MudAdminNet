using Microsoft.Extensions.Options;

using StackExchange.Redis;

namespace MudAdmin.Caching.Redis;

/// <summary>Redis 连接热替换端口（安装向导写入缓存配置后由组合根调用）。</summary>
public interface IRedisConnectionReloader
{
    /// <summary>当前配置是否已具备连接串</summary>
    bool IsConfigured { get; }

    /// <summary>按当前配置重建连接；返回 false 表示未配置或替换失败（调用方降级为"需重启"）。</summary>
    Task<bool> ReloadAsync(CancellationToken ct = default);
}

/// <summary>
/// 连接被替换后需要重建外部状态的组件（典型是 Redis 订阅）：
/// <see cref="Microsoft.Extensions.Caching.StackExchangeRedis"/> 的发布订阅绑定在具体连接上，
/// 换连接后旧订阅随旧连接一起失效，必须重订阅。
/// </summary>
public interface IRedisReconnectHandler
{
    /// <summary>新连接已就绪，重建订阅等外部状态</summary>
    Task OnRedisReconnectedAsync(CancellationToken ct);
}

/// <summary>
/// Redis 连接的唯一持有者与运行期替换入口：
/// <list type="bullet">
/// <item>连接串与库号每次从 <see cref="IOptionsMonitor{T}"/> 读取当前值，安装后重载配置即可生效；</item>
/// <item>配置未变化时不做任何切换，避免无意义地打断现有订阅；</item>
/// <item>切换成功后驱动 <see cref="IRedisReconnectHandler"/> 重新订阅。</item>
/// </list>
/// </summary>
public sealed partial class RedisConnectionReloader : IRedisConnectionReloader, IDisposable
{
    private static readonly TimeSpan DrainDelay = TimeSpan.FromSeconds(30);

    private readonly IOptionsMonitor<RedisOptions> _options;
    private readonly IServiceProvider _services;
    private readonly ILogger<RedisConnectionReloader> _logger;
    private readonly object _gate = new();
    private readonly IConnectionMultiplexer _connection;

    /// <summary>上次成功切换时使用的参数快照（null 表示尚未建立过连接）</summary>
    private RedisTarget? _applied;

    public RedisConnectionReloader(IOptionsMonitor<RedisOptions> options, IServiceProvider services,
        ILogger<RedisConnectionReloader> logger)
    {
        _options = options;
        _services = services;
        _logger = logger;
        _connection = LazyConnection.Create(Build);
    }

    /// <summary>懒连接代理（全部缓存/锁/发布订阅/健康检查共用同一实例）</summary>
    public IConnectionMultiplexer Connection => _connection;

    /// <inheritdoc />
    public bool IsConfigured => _options.CurrentValue.IsConfigured;

    /// <inheritdoc />
    public async Task<bool> ReloadAsync(CancellationToken ct = default)
    {
        var current = _options.CurrentValue;
        if (!current.IsConfigured)
        {
            Log.LogWarning1(_logger);
            return false;
        }

        if (IsApplied(current))
        {
            // 配置未变化：保持现有连接与订阅（安装期"复用部署配置"路径走这里）
            return true;
        }

        if (!LazyConnection.TryReload(_connection, Build, DrainDelay))
        {
            Log.LogWarning2(_logger);
            return false;
        }

        Remember(current);

        foreach (var handler in _services.GetServices<IRedisReconnectHandler>())
        {
            try
            {
                await handler.OnRedisReconnectedAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning3(_logger, ex, handler.GetType().Name);
            }
        }

        Log.LogInformation2(_logger, current.Database, (int)DrainDelay.TotalSeconds);
        return true;
    }

    /// <summary>释放连接代理（容器停机；代理自身保证幂等）。</summary>
    public void Dispose() => _connection.Dispose();

    private IConnectionMultiplexer Build()
    {
        var current = _options.CurrentValue;
        if (!current.IsConfigured)
        {
            // 只在使用缓存能力时才给出可读提示，允许宿主正常启动，安装向导才能通过 /install/* 完成配置
            throw new InvalidOperationException(
                "尚未配置缓存连接（Redis:Configuration）：请先完成安装向导，或由运维在部署配置中填写");
        }

        Log.LogInformation1(_logger, current.Database);
        var connection = ConnectionMultiplexer.Connect(RedisConnectionFactory.Build(current));
        // 记录本次生效参数：后续 ReloadAsync 在配置未变化时直接短路，不打断现有订阅
        Remember(current);
        return connection;
    }

    private bool IsApplied(RedisOptions current)
    {
        lock (_gate)
        {
            return _applied is { } applied
                   && string.Equals(applied.Configuration, current.Configuration, StringComparison.Ordinal)
                   && applied.Database == current.Database;
        }
    }

    private void Remember(RedisOptions current)
    {
        lock (_gate)
        {
            _applied = new RedisTarget(current.Configuration, current.Database);
        }
    }

    /// <summary>连接目标快照（判断"配置是否变化"用，不含密码以外的其它可选项）</summary>
    private sealed record RedisTarget(string Configuration, int Database);

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "缓存连接未配置（Redis:Configuration 为空），跳过连接热替换")]
        public static partial void LogWarning1(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "缓存连接代理已释放，无法热替换，请重启服务")]
        public static partial void LogWarning2(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "缓存连接切换后 {Handler} 重连失败，相关订阅将保持降级")]
        public static partial void LogWarning3(ILogger logger, Exception exception, string handler);

        [LoggerMessage(Level = LogLevel.Information, Message = "Redis 连接生效库号：{Database}（来源：Redis:Database）")]
        public static partial void LogInformation1(ILogger logger, int database);

        [LoggerMessage(Level = LogLevel.Information, Message = "运行期缓存连接已切换：库号 {Database}，旧连接 {DrainSeconds} 秒后释放（在途命令不受影响）")]
        public static partial void LogInformation2(ILogger logger, int database, int drainSeconds);
    }
}
