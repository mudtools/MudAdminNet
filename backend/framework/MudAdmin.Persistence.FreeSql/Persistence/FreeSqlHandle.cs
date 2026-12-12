using System.Reflection;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>FreeSql 构建参数（注册期固定，运行期不变的部分）：模块程序集清单 + 构建后挂钩（加密 AOP）。</summary>
public sealed record FreeSqlBuildContext(Assembly[] ModuleAssemblies, Action<IFreeSql, IServiceProvider>? PostBuild);

/// <summary>FreeSql 运行期连接状态（安装完成后判定是否需要重启）</summary>
public enum FreeSqlReloadResult
{
    /// <summary>当前进程可直接使用新配置（尚未构建实例，或目标与已构建实例一致）</summary>
    Applied,

    /// <summary>尚未配置数据库连接</summary>
    NotConfigured,

    /// <summary>已按旧配置构建过实例且无法原子替换，必须重启进程</summary>
    RestartRequired,
}

/// <summary>
/// FreeSql 实例句柄（单例）：主库/从库实例的唯一持有者，并决定安装完成后能否免重启生效。
/// <list type="bullet">
/// <item>实例按需构建（首个解析触发），构建参数取 <see cref="OptionsMonitor{T}"/> 的**当前值**——
/// 安装向导写入连接串并重载配置后，**尚未构建过**的实例自然使用新配置，这是首次安装的主路径；</item>
/// <item>连接串为空时抛中文异常且**不缓存**（DI 不缓存工厂异常），因此安装前被 <c>/health/ready</c>
/// 提前命中也只是当次失败，不会留下空实例；</item>
/// <item>已构建实例**不做运行期替换**：keyed 单例已被 DI 缓存，替换句柄内的引用只会造成
/// "容器里一半旧连接、作用域里一半新连接"的静默分裂。此时 <see cref="Reload"/> 返回 false，
/// 由安装向导降级为"需重启"，绝不假装已生效。目标配置与已构建实例一致时返回 true（无需重建）。</item>
/// </list>
/// </summary>
public sealed partial class FreeSqlHandle : IDisposable
{
    private readonly object _gate = new();
    private readonly IServiceProvider _services;
    private readonly IOptionsMonitor<FreeSqlOptions> _options;
    private readonly FreeSqlBuildContext _buildContext;
    private readonly ILogger<FreeSqlHandle> _logger;
    private IFreeSql? _primary;
    private IFreeSql? _replica;
    private FreeSqlTarget? _primaryTarget;
    private FreeSqlTarget? _replicaTarget;
    private bool _replicaResolved;
    private bool _disposed;

    public FreeSqlHandle(IServiceProvider services, IOptionsMonitor<FreeSqlOptions> options,
        FreeSqlBuildContext buildContext, ILogger<FreeSqlHandle> logger)
    {
        _services = services;
        _options = options;
        _buildContext = buildContext;
        _logger = logger;
    }

    /// <summary>主库原始实例（业务默认走 Scoped 代理，此实例只供工作单元引擎持有）</summary>
    public IFreeSql Primary
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_primary is null)
                {
                    var current = _options.CurrentValue;
                    _primary = BuildPrimary(current);
                }

                return _primary;
            }
        }
    }

    /// <summary>从库原始实例：未启用读写分离或未配置从库串时与主库是同一对象（零行为变化）</summary>
    public IFreeSql Replica
    {
        get
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                var current = _options.CurrentValue;
                _replicaResolved = true;
                if (!UsesReplica(current))
                {
                    return _primary ??= BuildPrimary(current);
                }

                if (_replica is null)
                {
                    _replica = Build(current, slave: true);
                    _replicaTarget = FreeSqlTarget.From(current, slave: true);
                }

                return _replica;
            }
        }
    }

    /// <summary>
    /// 判断当前进程能否在不重启的情况下使用新配置的连接：
    /// 尚未构建任何实例（首次安装的常规路径）或目标配置与已构建实例一致时返回 <see cref="FreeSqlReloadResult.Applied"/>；
    /// 已按旧配置构建过实例时返回 <see cref="FreeSqlReloadResult.RestartRequired"/>
    /// （实例被 DI 缓存、无法原子替换），由调用方降级为"需重启"。
    /// </summary>
    public FreeSqlReloadResult Reload(bool log = true)
    {
        var current = _options.CurrentValue;
        if (string.IsNullOrWhiteSpace(current.ConnectionString))
        {
            return FreeSqlReloadResult.NotConfigured;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return FreeSqlReloadResult.RestartRequired;
            }

            if (_primary is not null
                && (_primaryTarget is not { } built
                    || !built.Matches(FreeSqlTarget.From(current, slave: false))))
            {
                if (log)
                {
                    Log.LogWarning2(_logger);
                }
                return FreeSqlReloadResult.RestartRequired;
            }

            // keyed 从库一旦被解析就会被 DI 永久缓存。只有在尚未解析时才允许按新配置构建，
            // 否则启用/禁用/更换从库都必须重启，避免容器继续持有旧从库或主库实例。
            if (_replicaResolved)
            {
                var usesReplica = UsesReplica(current);
                if (usesReplica != (_replicaTarget is not null)
                    || (usesReplica && !_replicaTarget!.Matches(FreeSqlTarget.From(current, slave: true))))
                {
                    if (log)
                    {
                        Log.LogWarning2(_logger);
                    }
                    return FreeSqlReloadResult.RestartRequired;
                }
            }

            if (_primary is null && log)
            {
                Log.LogInformation1(_logger, current.Provider);
            }

            return FreeSqlReloadResult.Applied;
        }
    }

    /// <summary>释放当前持有的实例（宿主停机）。</summary>
    public void Dispose()
    {
        IFreeSql? primary;
        IFreeSql? replica;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            primary = _primary;
            replica = _replica;
            _primary = null;
            _replica = null;
        }

        primary?.Dispose();
        replica?.Dispose();
    }

    private IFreeSql BuildPrimary(FreeSqlOptions options)
    {
        var primary = Build(options, slave: false);
        _primaryTarget = FreeSqlTarget.From(options, slave: false);
        return primary;
    }

    private static bool UsesReplica(FreeSqlOptions options)
        => options.SlaveEnabled && !string.IsNullOrWhiteSpace(options.SlaveConnectionString);

    private IFreeSql Build(FreeSqlOptions options, bool slave)
    {
        var connectionString = slave ? options.SlaveConnectionString : options.ConnectionString;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "尚未配置数据库连接（FreeSql:ConnectionString）：请先完成首次安装向导，或由运维在部署配置中填写");
        }

        var fsql = FreeSqlConfigurator.Build(options, _services, _buildContext.ModuleAssemblies,
            _buildContext.PostBuild, connectionString, autoSyncStructure: !slave && options.AutoSyncStructure);

        // 本地多进程共用同一个 SQLite 文件：建连即切 WAL（幂等；只影响 sqlite 文件库，从库跳过）
        if (!slave && string.Equals(options.Provider, "sqlite", StringComparison.OrdinalIgnoreCase))
        {
            SqlitePragmas.EnsureWriteAheadLog(fsql, _logger);
        }

        return fsql;
    }

    /// <summary>实例构建时的目标快照（判断"新配置是否等价于已建实例"用）</summary>
    private sealed record FreeSqlTarget(string Provider, string ConnectionString, bool AutoSyncStructure)
    {
        public static FreeSqlTarget From(FreeSqlOptions options, bool slave)
            => new(options.Provider.ToLowerInvariant(),
                slave ? options.SlaveConnectionString ?? string.Empty : options.ConnectionString,
                !slave && options.AutoSyncStructure);

        public bool Matches(FreeSqlTarget other)
            => string.Equals(Provider, other.Provider, StringComparison.Ordinal)
               && string.Equals(ConnectionString, other.ConnectionString, StringComparison.Ordinal)
               && AutoSyncStructure == other.AutoSyncStructure;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "运行期数据库连接将按新配置构建（provider={Provider}），无需重启")]
        public static partial void LogInformation1(ILogger logger, string provider);

        [LoggerMessage(Level = LogLevel.Warning, Message = "数据库连接已按旧配置构建且无法原子替换，本次热加载降级为需重启")]
        public static partial void LogWarning2(ILogger logger);
    }
}
