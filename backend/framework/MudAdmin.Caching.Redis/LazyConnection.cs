using System.Reflection;

using StackExchange.Redis;

namespace MudAdmin.Caching.Redis;

/// <summary>
/// Redis 懒连接代理工厂：用 <see cref="DispatchProxy"/> 动态代理 <see cref="IConnectionMultiplexer"/>，
/// 仅在首次真正访问连接成员时才建立连接，避免应用启动 / DI 容器校验阶段因 Redis 不可用而中断
/// （与源端 Redisson 懒连接语义一致）。连接失败不缓存，下次访问自动重试。
/// 采用动态代理可自动覆盖接口全部成员，无需随 StackExchange.Redis 升级手工补齐。
/// </summary>
public static class LazyConnection
{
    /// <summary>创建懒连接代理</summary>
    public static IConnectionMultiplexer Create(Func<LazyConnectionTarget> factory)
    {
        var proxy = DispatchProxy.Create<IConnectionMultiplexerProxy, LazyDispatchProxy>();
        ((LazyDispatchProxy)(object)proxy).Factory = factory;
        return proxy;
    }

    /// <summary>
    /// 运行期替换连接工厂（安装向导写入缓存配置后热切换）：返回 false 表示代理已释放。
    /// 旧连接延迟关闭——在途命令仍可能引用它，立即 Dispose 会让请求抛 <see cref="ObjectDisposedException"/>。
    /// </summary>
    public static bool TryReload(IConnectionMultiplexer multiplexer, LazyConnectionTarget target,
        TimeSpan drainDelay)
        => multiplexer is LazyDispatchProxy proxy && proxy.Swap(target, drainDelay);

    /// <summary>连接与库号的原子快照，避免配置热切换时混用不同目标的连接和数据库。</summary>
    public sealed record LazyConnectionTarget(IConnectionMultiplexer Connection, int DatabaseIndex);

    /// <summary>从同一连接快照解析数据库对象。</summary>
    public static IDatabase GetDatabase(IConnectionMultiplexer multiplexer, int fallbackDatabaseIndex)
        => multiplexer is LazyDispatchProxy proxy
            ? proxy.ResolveDatabase()
            : multiplexer.GetDatabase(fallbackDatabaseIndex);

    /// <summary>从同一连接快照解析库号。</summary>
    public static int GetDatabaseIndex(IConnectionMultiplexer multiplexer, int fallbackDatabaseIndex)
        => multiplexer is LazyDispatchProxy proxy
            ? proxy.ResolveDatabaseIndex()
            : fallbackDatabaseIndex;

    /// <summary>从同一连接快照解析服务端与库号，供 SCAN/DBSIZE 等联合操作使用。</summary>
    public static (IServer Server, int DatabaseIndex) GetServerTarget(IConnectionMultiplexer multiplexer,
        int fallbackDatabaseIndex)
        => multiplexer is LazyDispatchProxy proxy
            ? proxy.ResolveServerTarget()
            : (multiplexer.GetServer(multiplexer.GetEndPoints().First()), fallbackDatabaseIndex);

    /// <summary>被代理的接口类型标记（DispatchProxy.Create 的 T 必须为接口）</summary>
    public interface IConnectionMultiplexerProxy : IConnectionMultiplexer;

    /// <summary>转发代理：首次调用建立真实连接，Dispose/DisposeAsync 优雅关闭</summary>
    public class LazyDispatchProxy : DispatchProxy
    {
        private readonly Lock _gate = new();
        private IConnectionMultiplexer? _inner;
        private int _databaseIndex;
        private bool _disposed;

        /// <summary>真实连接工厂（由 <see cref="LazyConnection.Create"/> 注入）</summary>
        internal Func<LazyConnectionTarget>? Factory { get; set; }

        /// <summary>替换连接与库号快照，旧连接延迟释放以降低在途命令立即失效的风险。</summary>
        internal bool Swap(LazyConnectionTarget target, TimeSpan drainDelay)
        {
            IConnectionMultiplexer? previous;
            lock (_gate)
            {
                if (_disposed)
                {
                    return false;
                }

                previous = _inner;
                _inner = target.Connection;
                _databaseIndex = target.DatabaseIndex;
                Factory = () => target;
            }

            if (previous is not null)
            {
                DisposeLater(previous, drainDelay);
            }

            return true;
        }

        private static void DisposeLater(IConnectionMultiplexer previous, TimeSpan delay)
        {
            if (delay <= TimeSpan.Zero)
            {
                previous.Dispose();
                return;
            }

            _ = Task.Delay(delay).ContinueWith(
                _ =>
                {
                    // 延迟关闭是旁路清理：失败不影响新连接，异常不外抛
                    try
                    {
                        previous.Dispose();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private IConnectionMultiplexer Inner
        {
            get
            {
                if (_inner is { } connected)
                {
                    return connected;
                }
                lock (_gate)
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    var factory = Factory ?? throw new InvalidOperationException("Redis 懒连接未配置工厂");
                    var target = factory();
                    _inner = target.Connection;
                    _databaseIndex = target.DatabaseIndex;
                    return _inner;
                }
            }
        }

        internal IDatabase ResolveDatabase()
        {
            lock (_gate)
            {
                return Inner.GetDatabase(_databaseIndex);
            }
        }

        internal int ResolveDatabaseIndex()
        {
            lock (_gate)
            {
                _ = Inner;
                return _databaseIndex;
            }
        }

        internal (IServer Server, int DatabaseIndex) ResolveServerTarget()
        {
            lock (_gate)
            {
                var inner = Inner;
                return (inner.GetServer(inner.GetEndPoints().First()), _databaseIndex);
            }
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
            }

            // 立即返回、不触发连接：释放语义 + 纯状态读取。
            // case 标签全部由 nameof 常量拼出，StackExchange.Redis 升级新增成员时会静默落入反射分支而非拼错名字。
            switch (targetMethod.Name)
            {
                case nameof(IConnectionMultiplexer.Dispose):
                    DisposeInner();
                    return null;
                case nameof(IConnectionMultiplexer.DisposeAsync):
                    DisposeInner();
                    return ValueTask.CompletedTask;
                case "get_" + nameof(IConnectionMultiplexer.IsConnected):
                    return _inner?.IsConnected ?? false;
                case "get_" + nameof(IConnectionMultiplexer.IsConnecting):
                    return _inner?.IsConnecting ?? false;
                case "get_" + nameof(IConnectionMultiplexer.OperationCount):
                    return _inner?.OperationCount ?? 0;
                case "get_" + nameof(IConnectionMultiplexer.Configuration):
                    return _inner?.Configuration;
                case "get_" + nameof(IConnectionMultiplexer.ClientName):
                    return _inner?.ClientName ?? string.Empty;
                case "get_" + nameof(IConnectionMultiplexer.TimeoutMilliseconds):
                    return _inner?.TimeoutMilliseconds ?? 5000;
                case "get_" + nameof(IConnectionMultiplexer.StormLogThreshold):
                    return _inner?.StormLogThreshold;
                // PreserveAsyncOrder / IncludeDetailInExceptions 在 StackExchange.Redis 3.x 已标记 Obsolete
                // （后者为 error 级），不再为其引入强类型绑定；如被读取会落入下方反射分支，行为与原实现一致。
            }

            try
            {
                return targetMethod.Invoke(Inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                // 保留原始异常类型（RedisException/RedisConnectionException 等），避免被包装后丢失语义
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private void DisposeInner()
        {
            IConnectionMultiplexer? current;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                current = _inner;
                _inner = null;
            }
            current?.Dispose();
        }
    }
}
