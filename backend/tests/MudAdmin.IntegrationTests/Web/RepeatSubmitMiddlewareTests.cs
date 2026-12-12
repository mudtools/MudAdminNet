using MudAdmin.SharedKernel.Web;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Filters;
using MudAdmin.Api.Middleware;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 防重复提交中间件测试（对应源 @RepeatSubmit）：
/// 首次放行、窗口内重复拦截（HTTP 200 + 业务码）、未标注不拦截、匿名请求不拦截。
/// </summary>
[Trait("Category", "Component")]
public class RepeatSubmitMiddlewareTests
{
    /// <summary>内存版缓存端口（仅实现 SETNX 语义）</summary>
    private sealed class FakeCache : ICacheStore
    {
        private readonly Dictionary<string, object?> _store = [];

        public bool SetIfNotExistsResult { get; set; } = true;
        public string? LastKey { get; private set; }
        public int NextCalls { get; set; }

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
            => Task.FromResult(_store.TryGetValue(key, out var value) ? (T?)value : default);

        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
            CancellationToken ct = default)
        {
            var result = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                if (_store.TryGetValue(key, out var value) && value is T typed)
                {
                    result[key] = typed;
                }
            }
            return Task.FromResult<IReadOnlyDictionary<string, T>>(result);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            _store[key] = value;
            return Task.CompletedTask;
        }

        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            foreach (var (key, value) in values)
            {
                _store[key] = value;
            }
            return Task.CompletedTask;
        }

        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            LastKey = key;
            if (!SetIfNotExistsResult)
            {
                return Task.FromResult(false);
            }
            _store[key] = value;
            return Task.FromResult(true);
        }

        public Task<bool> RemoveAsync(string key, CancellationToken ct = default)
            => Task.FromResult(_store.Remove(key));

        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
            => Task.FromResult(_store.ContainsKey(key));

        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
            => Task.FromResult(1L);

        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default)
        {
            var value = _store.TryGetValue(key, out var v) ? (T?)v : default;
            _store.Remove(key);
            return Task.FromResult(value);
        }

        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
        {
            var set = _store.TryGetValue(key, out var v) && v is HashSet<string> s ? s : [];
            set.Add(member);
            _store[key] = set;
            return Task.CompletedTask;
        }

        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default)
        {
            if (_store.TryGetValue(key, out var v) && v is HashSet<string> set)
            {
                set.Remove(member);
            }
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>(
                _store.TryGetValue(key, out var v) && v is HashSet<string> set ? set.ToList() : []);
    }

    private sealed class ChunkedReadStream(byte[] buffer, int maxChunk) : MemoryStream(buffer)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => base.ReadAsync(buffer[..Math.Min(buffer.Length, maxChunk)], cancellationToken);
    }

    private sealed class FakeCurrentUser(LoginUser? user) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = user;
    }

    private static DefaultHttpContext BuildContext(string body, RepeatSubmitAttribute? attribute, bool loggedIn)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/system/user";
        context.Request.ContentType = "application/json";
        var bytes = Encoding.UTF8.GetBytes(body);
        context.Request.ContentLength = bytes.Length;
        context.Request.Body = new MemoryStream(bytes);
        context.Response.Body = new MemoryStream();

        if (attribute is not null)
        {
            var descriptor = new ControllerActionDescriptor
            {
                ControllerTypeInfo = typeof(RepeatSubmitMiddlewareTests).GetTypeInfo(),
                ActionName = "Test"
            };
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
                new EndpointMetadataCollection(attribute, descriptor), "repeat-test"));
        }

        if (!loggedIn)
        {
            context.Items["anonymous"] = true;
        }
        return context;
    }

    private static (RepeatSubmitMiddleware Middleware, FakeCache Cache) Build(bool acquire = true)
    {
        var cache = new FakeCache { SetIfNotExistsResult = acquire };
        var middleware = new RepeatSubmitMiddleware(_ =>
        {
            cache.NextCalls++;
            return Task.CompletedTask;
        });
        return (middleware, cache);
    }

    private static LoginUser User() => new() { UserId = 1, Username = "admin" };

    [Fact]
    public async Task 首次提交应放行()
    {
        var context = BuildContext("{\"userName\":\"a\"}", new RepeatSubmitAttribute(), loggedIn: true);
        var (middleware, cache) = Build();

        await middleware.InvokeAsync(context, cache, new FakeCurrentUser(User()));

        Assert.Equal(200, context.Response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 分块短读请求应使用完整请求体计算幂等键(bool unknownLength)
    {
        const string body = "{\"userName\":\"alice\",\"remark\":\"complete-body\"}";
        var chunkedContext = BuildContext(body, new RepeatSubmitAttribute(), loggedIn: true);
        chunkedContext.Request.Body = new ChunkedReadStream(Encoding.UTF8.GetBytes(body), 3);
        if (unknownLength)
        {
            chunkedContext.Request.ContentLength = null;
        }
        var normalContext = BuildContext(body, new RepeatSubmitAttribute(), loggedIn: true);
        var (chunkedMiddleware, chunkedCache) = Build();
        var (normalMiddleware, normalCache) = Build();
        var user = new FakeCurrentUser(User());

        await chunkedMiddleware.InvokeAsync(chunkedContext, chunkedCache, user);
        await normalMiddleware.InvokeAsync(normalContext, normalCache, user);

        Assert.NotNull(chunkedCache.LastKey);
        Assert.Equal(normalCache.LastKey, chunkedCache.LastKey);
    }

    [Fact]
    public async Task 首个分块之后的内容变化应改变幂等键()
    {
        var firstContext = BuildContext("{\"userName\":\"alice\",\"remark\":\"first\"}",
            new RepeatSubmitAttribute(), loggedIn: true);
        firstContext.Request.Body = new ChunkedReadStream(Encoding.UTF8.GetBytes("{\"userName\":\"alice\",\"remark\":\"first\"}"), 3);
        var secondContext = BuildContext("{\"userName\":\"alice\",\"remark\":\"other\"}",
            new RepeatSubmitAttribute(), loggedIn: true);
        secondContext.Request.Body = new ChunkedReadStream(Encoding.UTF8.GetBytes("{\"userName\":\"alice\",\"remark\":\"other\"}"), 3);
        var (firstMiddleware, firstCache) = Build();
        var (secondMiddleware, secondCache) = Build();
        var user = new FakeCurrentUser(User());

        await firstMiddleware.InvokeAsync(firstContext, firstCache, user);
        await secondMiddleware.InvokeAsync(secondContext, secondCache, user);

        Assert.NotEqual(firstCache.LastKey, secondCache.LastKey);
    }

    [Fact]
    public async Task 窗口内重复提交应返回业务错误()
    {
        var context = BuildContext("{\"userName\":\"a\"}", new RepeatSubmitAttribute { Message = "重复提交啦" },
            loggedIn: true);
        var (middleware, cache) = Build(acquire: false);

        await middleware.InvokeAsync(context, cache, new FakeCurrentUser(User()));

        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        var payload = await reader.ReadToEndAsync();
        Assert.Contains("重复提交啦", payload);
        Assert.Equal(200, context.Response.StatusCode);
    }

    [Fact]
    public async Task 未标注端点不应拦截()
    {
        var context = BuildContext("{}", attribute: null, loggedIn: true);
        var (middleware, cache) = Build(acquire: false);

        await middleware.InvokeAsync(context, cache, new FakeCurrentUser(User()));

        Assert.Equal(200, context.Response.StatusCode);
    }

    [Fact]
    public async Task 业务幂等端点带幂等头时应跳过弱防重并继续办理()
    {
        var context = BuildContext("{}", new RepeatSubmitAttribute { UseIdempotencyKey = true }, loggedIn: true);
        context.Request.Headers["Idempotency-Key"] = "mobile-write-key";
        var (middleware, cache) = Build(acquire: false);

        await middleware.InvokeAsync(context, cache, new FakeCurrentUser(User()));

        Assert.Equal(1, cache.NextCalls);
        Assert.Null(cache.LastKey);
        Assert.Equal(200, context.Response.StatusCode);
    }

    [Theory]
    [InlineData(false, "mobile-write-key")]
    [InlineData(true, null)]
    [InlineData(true, "")]
    [InlineData(true, " ")]
    public async Task 未启用业务幂等或缺少有效幂等头时仍应执行弱防重(
        bool useIdempotencyKey, string? idempotencyKey)
    {
        var context = BuildContext("{}", new RepeatSubmitAttribute
        {
            UseIdempotencyKey = useIdempotencyKey
        }, loggedIn: true);
        if (idempotencyKey is not null)
        {
            context.Request.Headers["Idempotency-Key"] = idempotencyKey;
        }
        var (middleware, cache) = Build(acquire: false);

        await middleware.InvokeAsync(context, cache, new FakeCurrentUser(User()));

        Assert.Equal(0, cache.NextCalls);
        Assert.NotNull(cache.LastKey);
        Assert.Equal(200, context.Response.StatusCode);
    }

    [Fact]
    public async Task 匿名请求不应拦截()
    {
        var context = BuildContext("{}", new RepeatSubmitAttribute(), loggedIn: false);
        var (middleware, cache) = Build(acquire: false);

        await middleware.InvokeAsync(context, cache, new FakeCurrentUser(null));

        Assert.Equal(200, context.Response.StatusCode);
    }
}
