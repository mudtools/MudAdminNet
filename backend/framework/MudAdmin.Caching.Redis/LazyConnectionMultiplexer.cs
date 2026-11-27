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
    public static IConnectionMultiplexer Create(Func<IConnectionMultiplexer> factory)
    {
        var proxy = DispatchProxy.Create<IConnectionMultiplexerProxy, LazyDispatchProxy>();
        ((LazyDispatchProxy)(object)proxy).Factory = factory;
        return proxy;
    }

    /// <summary>
    /// 运行期替换连接工厂（安装向导写入缓存配置后热切换）：返回 false 表示代理已释放。
    /// 旧连接延迟关闭——在途命令仍可能引用它，立即 Dispose 会让请求抛 <see cref="ObjectDisposedException"/>。
    /// </summary>
    public static bool TryReload(IConnectionMultiplexer multiplexer, Func<IConnectionMultiplexer> factory,
        TimeSpan drainDelay)
        => multiplexer is LazyDispatchProxy proxy && proxy.Swap(factory, drainDelay);

    /// <summary>被代理的接口类型标记（DispatchProxy.Create 的 T 必须为接口）</summary>
    public interface IConnectionMultiplexerProxy : IConnectionMultiplexer;

    /// <summary>转发代理：首次调用建立真实连接，Dispose/DisposeAsync 优雅关闭</summary>
    public class LazyDispatchProxy : DispatchProxy
    {
        private readonly Lock _gate = new();
        private IConnectionMultiplexer? _inner;
        private bool _disposed;

        /// <summary>真实连接工厂（由 <see cref="LazyConnection.Create"/> 注入）</summary>
        internal Func<IConnectionMultiplexer>? Factory { get; set; }

        /// <summary>替换连接工厂并丢弃当前内部实例（下一次访问时才真正建连）。</summary>
        internal bool Swap(Func<IConnectionMultiplexer> factory, TimeSpan drainDelay)
        {
            IConnectionMultiplexer? previous;
            lock (_gate)
            {
                if (_disposed)
                {
                    return false;
                }

                previous = _inner;
                _inner = null;
                Factory = factory;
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
                    return _inner ??= factory();
                }
            }
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
            }

            // 立即返回、不触发连接：释放语义 + 纯状态读取
            switch (targetMethod.Name)
            {
                case "Dispose":
                    DisposeInner();
                    return null;
                case "DisposeAsync":
                    DisposeInner();
                    return ValueTask.CompletedTask;
                case "get_IsConnected":
                    return _inner?.IsConnected ?? false;
                case "get_IsConnecting":
                    return _inner?.IsConnecting ?? false;
                case "get_OperationCount":
                    return _inner?.OperationCount ?? 0;
                case "get_Configuration":
                    return _inner?.Configuration;
                case "get_ClientName":
                    return _inner?.ClientName ?? string.Empty;
                case "get_TimeoutMilliseconds":
                    return _inner?.TimeoutMilliseconds ?? 5000;
                case "get_PreserveAsyncOrder":
                case "get_IncludeDetailInExceptions":
                case "get_StormLogThreshold":
                    return _inner is null ? null : targetMethod.Invoke(_inner, args);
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
