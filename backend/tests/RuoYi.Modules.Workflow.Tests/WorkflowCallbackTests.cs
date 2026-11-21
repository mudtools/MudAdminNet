using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Modules.Workflow.Application;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Dtos;
using RuoYi.Modules.Workflow.Persistence;
using RuoYi.SharedKernel.Exceptions;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Modules.Workflow.Tests;

/// <summary>
/// 跨栈流程事件回调测试（docs §5.6/R16）：共享密钥校验、状态合法性、事件键幂等、业务回写广播。
/// </summary>
public class WorkflowCallbackTests
{
    private sealed class FakeOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;

        public T Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    /// <summary>只实现幂等所需语义的内存缓存</summary>
    private sealed class FakeCache : ICacheStore
    {
        private readonly HashSet<string> _keys = [];

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => Task.FromResult<T?>(default);

        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<string, T>>(new Dictionary<string, T>(StringComparer.Ordinal));

        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            _keys.Add(key);
            return Task.CompletedTask;
        }

        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            foreach (var (key, _) in values)
            {
                _keys.Add(key);
            }
            return Task.CompletedTask;
        }

        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
            CancellationToken ct = default)
            => Task.FromResult(_keys.Add(key));

        public Task<bool> RemoveAsync(string key, CancellationToken ct = default)
            => Task.FromResult(_keys.Remove(key));

        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
            => Task.FromResult(_keys.Contains(key));

        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.FromResult(1L);

        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default) => Task.FromResult<T?>(default);

        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            _keys.Add(key);
            return Task.CompletedTask;
        }

        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class RecordingListener : IFlowProcessListener
    {
        public List<(string BusinessId, string Status)> Calls { get; } = [];

        public Task OnStatusChangedAsync(string businessId, string status, CancellationToken ct = default)
        {
            Calls.Add((businessId, status));
            return Task.CompletedTask;
        }
    }

    /// <summary>回写失败的业务监听器（模拟事务内异常）</summary>
    private sealed class ThrowingListener : IFlowProcessListener
    {
        public int Calls { get; private set; }

        public Task OnStatusChangedAsync(string businessId, string status, CancellationToken ct = default)
        {
            Calls++;
            throw new ServiceException("业务回写失败");
        }
    }

    private static WorkflowCallbackCommandHandler Handler(out RecordingListener listener, out FakeCache cache,
        bool allowAnonymous = false, string? secret = "s3cret")
    {
        listener = new RecordingListener();
        cache = new FakeCache();
        var options = new WorkflowCallbackOptions
        {
            AllowAnonymous = allowAnonymous,
            Secret = secret,
            IdempotencyHours = 24,
        };
        return new WorkflowCallbackCommandHandler(new FlowStatusBroadcaster([listener]), cache,
            new FakeOptionsMonitor<WorkflowCallbackOptions>(options),
            NullLogger<WorkflowCallbackCommandHandler>.Instance);
    }

    private static ProcessCallbackBo Body(string? eventKey = "evt-1") => new()
    {
        InstanceId = 99,
        BusinessId = "8801",
        FlowCode = "demo_leave",
        NodeCode = "short",
        FlowStatus = "waiting",
        EventKey = eventKey,
    };

    [Fact]
    public async Task 正确密钥应回写业务状态()
    {
        var handler = Handler(out var listener, out _);

        var applied = await handler.Handle(new WorkflowCallbackCommand(Body(), "s3cret"), default);

        Assert.True(applied);
        Assert.Equal([("8801", "waiting")], listener.Calls);
    }

    [Fact]
    public async Task 密钥错误应拒绝()
    {
        var handler = Handler(out var listener, out _);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new WorkflowCallbackCommand(Body(), "wrong"), default));
        Assert.Empty(listener.Calls);
    }

    [Fact]
    public async Task 未配置密钥且未放行时应拒绝()
    {
        var handler = Handler(out _, out _, secret: null);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new WorkflowCallbackCommand(Body(), null), default));
    }

    [Fact]
    public async Task 允许匿名时可不带密钥()
    {
        var handler = Handler(out var listener, out _, allowAnonymous: true);

        Assert.True(await handler.Handle(new WorkflowCallbackCommand(Body(), null), default));
        Assert.Single(listener.Calls);
    }

    [Fact]
    public async Task 相同事件键重复投递应只处理一次()
    {
        var handler = Handler(out var listener, out _);

        Assert.True(await handler.Handle(new WorkflowCallbackCommand(Body("evt-dup"), "s3cret"), default));
        Assert.False(await handler.Handle(new WorkflowCallbackCommand(Body("evt-dup"), "s3cret"), default));

        Assert.Single(listener.Calls);
    }

    [Fact]
    public async Task 未知状态应拒绝()
    {
        var handler = Handler(out _, out _);
        var body = Body();
        body.FlowStatus = "unknown-state";

        await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new WorkflowCallbackCommand(body, "s3cret"), default));
    }

    [Fact]
    public async Task 缺少业务id应拒绝()
    {
        var handler = Handler(out _, out _);
        var body = Body();
        body.BusinessId = " ";

        await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new WorkflowCallbackCommand(body, "s3cret"), default));
    }

    [Fact]
    public async Task 回写失败应释放幂等键以便重投()
    {
        var listener = new ThrowingListener();
        var cache = new FakeCache();
        var handler = new WorkflowCallbackCommandHandler(new FlowStatusBroadcaster([listener]), cache,
            new FakeOptionsMonitor<WorkflowCallbackOptions>(new WorkflowCallbackOptions { Secret = "s3cret" }),
            NullLogger<WorkflowCallbackCommandHandler>.Instance);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new WorkflowCallbackCommand(Body("evt-retry"), "s3cret"), default));
        Assert.False(await cache.ExistsAsync(WorkflowCallbackCommandHandler.IdempotencyKeyPrefix + "evt-retry"));

        // 重投必须再次进入业务回写，而不是被残留幂等键当作重复请求丢弃
        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new WorkflowCallbackCommand(Body("evt-retry"), "s3cret"), default));
        Assert.Equal(2, listener.Calls);
    }
}
