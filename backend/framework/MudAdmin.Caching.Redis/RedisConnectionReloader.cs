using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;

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
    private readonly Func<RedisOptions, IConnectionMultiplexer> _connect;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private readonly IConnectionMultiplexer _connection;
    private int _disposed;

    /// <summary>已切换的连接目标（处理器是否就绪单独记录，失败重试不得重复建连）</summary>
    private RedisTarget? _applied;

    /// <summary>重连处理器已全部就绪的连接目标</summary>
    private RedisTarget? _handlersApplied;

    public RedisConnectionReloader(IOptionsMonitor<RedisOptions> options, IServiceProvider services,
        ILogger<RedisConnectionReloader> logger)
        : this(options, services, logger, Connect)
    {
    }

    internal RedisConnectionReloader(IOptionsMonitor<RedisOptions> options, IServiceProvider services,
        ILogger<RedisConnectionReloader> logger, Func<RedisOptions, IConnectionMultiplexer> connect)
    {
        _options = options;
        _services = services;
        _logger = logger;
        _connect = connect;
        _connection = LazyConnection.Create(() => BuildTarget(_options.CurrentValue));
    }

    /// <summary>懒连接代理（全部缓存/锁/发布订阅/健康检查共用同一实例）</summary>
    public IConnectionMultiplexer Connection => _connection;

    /// <inheritdoc />
    public bool IsConfigured => _options.CurrentValue.IsConfigured;

    /// <inheritdoc />
    public async Task<bool> ReloadAsync(CancellationToken ct = default)
    {
        await _reloadGate.WaitAsync(ct);
        LazyConnection.LazyConnectionTarget? pending = null;
        var swapped = false;
        try
        {
            var current = _options.CurrentValue;
            if (!current.IsConfigured)
            {
                Log.LogWarning1(_logger);
                return false;
            }

            if (IsApplied(current))
            {
                // 配置读取后又被改写时不能宣称当前目标已生效，交由下一次重试处理。
                if (!SameTarget(current, _options.CurrentValue))
                {
                    return false;
                }

                // 连接已经切换但处理器失败过：只补处理器，避免轮询反复建连并延迟释放旧连接。
                if (AreHandlersApplied(current))
                {
                    return true;
                }

                if (!await NotifyHandlersAsync(ct) || !SameTarget(current, _options.CurrentValue))
                {
                    return false;
                }

                RememberHandlers(current);
                return true;
            }

            pending = BuildTarget(current);
            // abortConnect=false 时 Connect 可能先返回，必须对同一快照的真实库执行命令才算连接可用。
            await pending.Connection.GetDatabase(pending.DatabaseIndex).PingAsync().WaitAsync(ct);

            if (!LazyConnection.TryReload(_connection, pending, DrainDelay))
            {
                Log.LogWarning2(_logger);
                return false;
            }
            swapped = true;
            RememberConnection(current);
            Log.LogInformation2(_logger, current.Database, (int)DrainDelay.TotalSeconds);

            if (!await NotifyHandlersAsync(ct) || !SameTarget(current, _options.CurrentValue))
            {
                return false;
            }

            RememberHandlers(current);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning4(_logger, ex);
            return false;
        }
        finally
        {
            if (pending is not null && !swapped)
            {
                pending.Connection.Dispose();
            }
            _reloadGate.Release();
        }
    }

    /// <summary>释放连接代理（容器停机；代理自身保证幂等）。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _connection.Dispose();
            _reloadGate.Dispose();
        }
    }

    private LazyConnection.LazyConnectionTarget BuildTarget(RedisOptions current)
    {
        if (!current.IsConfigured)
        {
            // 只在使用缓存能力时才给出可读提示，允许宿主正常启动，安装向导才能通过 /install/* 完成配置
            throw new InvalidOperationException(
                "尚未配置缓存连接（Redis:Configuration）：请先完成安装向导，或由运维在部署配置中填写");
        }

        Log.LogInformation1(_logger, current.Database);
        return new LazyConnection.LazyConnectionTarget(_connect(current), current.Database);
    }

    private static IConnectionMultiplexer Connect(RedisOptions current)
        => ConnectionMultiplexer.Connect(RedisConnectionFactory.Build(current));

    private static bool SameTarget(RedisOptions left, RedisOptions right)
        => string.Equals(left.Configuration, right.Configuration, StringComparison.Ordinal)
           && left.Database == right.Database;

    private bool IsApplied(RedisOptions current)
    {
        lock (_gate)
        {
            return _applied is { } applied
                   && string.Equals(applied.Configuration, current.Configuration, StringComparison.Ordinal)
                   && applied.Database == current.Database;
        }
    }

    private bool AreHandlersApplied(RedisOptions current)
    {
        lock (_gate)
        {
            return _handlersApplied is { } applied
                   && string.Equals(applied.Configuration, current.Configuration, StringComparison.Ordinal)
                   && applied.Database == current.Database;
        }
    }

    private async Task<bool> NotifyHandlersAsync(CancellationToken ct)
    {
        var success = true;
        foreach (var handler in _services.GetServices<IRedisReconnectHandler>())
        {
            try
            {
                await handler.OnRedisReconnectedAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                success = false;
                Log.LogWarning3(_logger, ex, handler.GetType().Name);
            }
        }

        return success;
    }

    private void RememberConnection(RedisOptions current)
    {
        lock (_gate)
        {
            _applied = new RedisTarget(current.Configuration, current.Database);
            _handlersApplied = null;
        }
    }

    private void RememberHandlers(RedisOptions current)
    {
        lock (_gate)
        {
            _handlersApplied = new RedisTarget(current.Configuration, current.Database);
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

        [LoggerMessage(Level = LogLevel.Warning, Message = "Redis 新连接验证失败，本次热加载未完成")]
        public static partial void LogWarning4(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "运行期缓存连接已切换：库号 {Database}，旧连接最多等待 {DrainSeconds} 秒后释放")]
        public static partial void LogInformation2(ILogger logger, int database, int drainSeconds);
    }
}
