using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Mediator;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.RateLimiting;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.Pipeline;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests;

[Trait("Category", "Performance")]
public sealed class MiddlewarePerformanceTests(ITestOutputHelper output) : IDisposable
{
    private const int WarmupIterations = 10;
    private static readonly LoginUser TestUser = new()
    {
        UserId = 7,
        Username = "performance-user",
        ClientKey = "client-a"
    };

    public void Dispose()
    {
        CurrentUserAmbient.Clear();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(128, false, 300)]
    [InlineData(512, true, 150)]
    [InlineData(2_000, false, 80)]
    [InlineData(2_000, true, 60)]
    public async Task Xss_JSON清洗_不同报文与命中状态应输出吞吐(int itemCount, bool dirty, int iterations)
    {
        var payload = Encoding.UTF8.GetBytes(CreateXssPayload(itemCount, dirty));
        var middleware = new XssMiddleware(static context =>
            context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted),
            NullLogger<XssMiddleware>.Instance);
        var options = new StaticOptionsMonitor<XssOptions>(new XssOptions());

        var correctness = NewContext("POST", "/demo/performance", payload);
        await middleware.InvokeAsync(correctness, options, TimeProvider.System);
        var sanitized = await ReadRequestBodyAsync(correctness);
        Assert.DoesNotContain("<script>", sanitized, StringComparison.Ordinal);

        var measurement = await MeasureAsync(iterations, async () =>
        {
            var context = NewContext("POST", "/demo/performance", payload);
            await middleware.InvokeAsync(context, options, TimeProvider.System);
        });

        Assert.True(measurement.Elapsed < TimeSpan.FromSeconds(45),
            $"XSS 压力用例超时：{measurement.Elapsed.TotalSeconds:F2}s");
        WriteMetric($"XSS JSON dirty={dirty} bytes={payload.Length}", measurement);
    }

    [Theory]
    [InlineData(4 * 1024, 150)]
    [InlineData(64 * 1024, 50)]
    public async Task ApiCrypto_请求解密_不同报文应输出吞吐(int targetBytes, int iterations)
    {
        var keys = CryptoKeys.Instance;
        var options = new ApiDecryptOptions
        {
            Enabled = true,
            PrivateKey = keys.PrivateKey,
            PublicKey = keys.PublicKey
        };
        var plain = CreateJsonPayload(targetBytes, "payload");
        var encrypted = Encoding.UTF8.GetBytes(EncryptAes(plain, AesKey));
        var header = EncryptKeyHeader(AesKey, keys.PublicKey);
        var middleware = new ApiCryptoMiddleware(static context =>
            context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted), Options.Create(options));

        var correctness = NewContext("POST", "/demo/crypto", encrypted);
        correctness.Request.Headers[options.HeaderFlag] = header;
        await middleware.InvokeAsync(correctness);
        Assert.Equal(plain, await ReadRequestBodyAsync(correctness));

        var measurement = await MeasureAsync(iterations, async () =>
        {
            var context = NewContext("POST", "/demo/crypto", encrypted);
            context.Request.Headers[options.HeaderFlag] = header;
            await middleware.InvokeAsync(context);
        });

        WriteMetric($"ApiCrypto 请求解密 bytes={plain.Length}", measurement);
    }

    [Theory]
    [InlineData(4 * 1024, 150)]
    [InlineData(64 * 1024, 50)]
    public async Task ApiCrypto_响应加密_不同报文应输出吞吐(int targetBytes, int iterations)
    {
        var keys = CryptoKeys.Instance;
        var options = new ApiDecryptOptions
        {
            Enabled = true,
            PrivateKey = keys.PrivateKey,
            PublicKey = keys.PublicKey
        };
        var payload = Encoding.UTF8.GetBytes(CreateJsonPayload(targetBytes, "payload"));
        var middleware = new ApiCryptoMiddleware(
            context => context.Response.Body.WriteAsync(payload, context.RequestAborted).AsTask(), Options.Create(options));

        var correctness = NewContext("GET", "/demo/crypto", metadata: [new ApiEncryptAttribute { Response = true }]);
        await middleware.InvokeAsync(correctness);
        var responseKey = DecryptKeyHeader(correctness.Response.Headers[options.HeaderFlag].ToString(), keys.PrivateKey);
        Assert.Equal(Encoding.UTF8.GetString(payload), DecryptAes(ReadResponse(correctness), responseKey));

        var measurement = await MeasureAsync(iterations, async () =>
        {
            var context = NewContext("GET", "/demo/crypto", metadata: [new ApiEncryptAttribute { Response = true }]);
            await middleware.InvokeAsync(context);
            Assert.NotEmpty(ReadResponse(context));
        });

        WriteMetric($"ApiCrypto 响应加密 bytes={payload.Length}", measurement);
    }

    [Fact]
    public async Task ApiCrypto_未命中明文端点应输出热路径吞吐()
    {
        var options = new ApiDecryptOptions { Enabled = true };
        var middleware = new ApiCryptoMiddleware(static context =>
            context.Response.WriteAsync("{}", context.RequestAborted), Options.Create(options));

        var measurement = await MeasureAsync(10_000, async () =>
        {
            var context = NewContext("GET", "/demo/plain");
            await middleware.InvokeAsync(context);
        });

        WriteMetric("ApiCrypto 明文透传", measurement);
    }

    [Fact]
    public async Task OperLog_请求响应采集应输出吞吐与分配()
    {
        var request = Encoding.UTF8.GetBytes(CreateJsonPayload(2 * 1024, "request"));
        var response = Encoding.UTF8.GetBytes(CreateJsonPayload(2 * 1024, "response"));
        var publisher = new CountingPublisher();
        var middleware = new OperLogMiddleware(
            context => context.Response.Body.WriteAsync(response, context.RequestAborted).AsTask(),
            NullLogger<OperLogMiddleware>.Instance);
        var attribute = new OperLogAttribute("性能测试");

        var measurement = await MeasureAsync(500, async () =>
        {
            var context = NewContext("POST", "/demo/operlog", request, [attribute]);
            await middleware.InvokeAsync(context, new StaticCurrentUser(TestUser), new StaticClientInfo("10.0.0.1"),
                publisher, TimeProvider.System, Options.Create(new OperLogOptions()));
        });

        Assert.Equal(510, publisher.Count);
        WriteMetric($"OperLog 请求响应采集 request={request.Length} response={response.Length}", measurement);
    }

    [Fact]
    public async Task OperLog_未标注端点应输出热路径吞吐()
    {
        var publisher = new CountingPublisher();
        var middleware = new OperLogMiddleware(_ => Task.CompletedTask, NullLogger<OperLogMiddleware>.Instance);

        var measurement = await MeasureAsync(10_000, async () =>
        {
            var context = NewContext("POST", "/demo/plain");
            await middleware.InvokeAsync(context, new StaticCurrentUser(TestUser), new StaticClientInfo(null),
                publisher, TimeProvider.System, Options.Create(new OperLogOptions()));
        });

        Assert.Equal(0, publisher.Count);
        WriteMetric("OperLog 未标注透传", measurement);
    }

    [Fact]
    public async Task OperLog_GET查询采集应输出吞吐与分配()
    {
        var publisher = new CountingPublisher();
        var middleware = new OperLogMiddleware(_ => Task.CompletedTask, NullLogger<OperLogMiddleware>.Instance);
        var attribute = new OperLogAttribute("性能测试", BusinessType.Query);

        var measurement = await MeasureAsync(3_000, async () =>
        {
            var context = NewContext("GET", "/demo/operlog", metadata: [attribute]);
            context.Request.QueryString = new QueryString(
                "?pageNum=1&pageSize=20&userName=admin&deptId=3&status=0&beginTime=2026-01-01&token=tkn-123");
            await middleware.InvokeAsync(context, new StaticCurrentUser(TestUser), new StaticClientInfo("10.0.0.1"),
                publisher, TimeProvider.System, Options.Create(new OperLogOptions { RecordQueries = true }));
        });

        Assert.Equal(3_010, publisher.Count);
        WriteMetric("OperLog GET 查询采集", measurement);
    }

    [Theory]
    [InlineData(256, 5_000)]
    [InlineData(8 * 1024, 1_500)]
    [InlineData(64 * 1024, 500)]
    public async Task RepeatSubmit_请求哈希_不同报文应输出吞吐与分配(int bodyBytes, int iterations)
    {
        var body = Encoding.UTF8.GetBytes(CreateJsonPayload(bodyBytes, "repeat"));
        var cache = new NoopCache(true);
        var middleware = new RepeatSubmitMiddleware(static context =>
            context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted));
        var attribute = new RepeatSubmitAttribute();

        var measurement = await MeasureAsync(iterations, async () =>
        {
            var context = NewContext("POST", "/demo/repeat", body, [attribute]);
            await middleware.InvokeAsync(context, cache, new StaticCurrentUser(TestUser));
        });

        Assert.Equal(iterations + WarmupIterations, cache.AcquireCount);
        WriteMetric($"RepeatSubmit 请求哈希 bytes={body.Length}", measurement);
    }

    [Fact]
    public async Task RepeatSubmit_拒绝路径应输出吞吐()
    {
        var body = Encoding.UTF8.GetBytes("""{"userName":"performance"}""");
        var cache = new NoopCache(false);
        var middleware = new RepeatSubmitMiddleware(_ => Task.CompletedTask);
        var attribute = new RepeatSubmitAttribute();

        var measurement = await MeasureAsync(2_000, async () =>
        {
            var context = NewContext("POST", "/demo/repeat", body, [attribute]);
            await middleware.InvokeAsync(context, cache, new StaticCurrentUser(TestUser));
            Assert.Contains("重复提交", ReadResponse(context), StringComparison.Ordinal);
        });

        WriteMetric("RepeatSubmit 拒绝路径", measurement);
    }

    [Theory]
    [InlineData(false, 2_000)]
    [InlineData(true, 5_000)]
    public async Task RateLimit_限流与直通应输出热路径吞吐(bool annotated, int iterations)
    {
        var limiter = new StaticRateLimiter(true);
        var middleware = new RateLimitMiddleware(_ => Task.CompletedTask, NullLogger<RateLimitMiddleware>.Instance);
        object[] metadata = annotated ? [new RateLimitAttribute(100, 60)] : [];

        var measurement = await MeasureAsync(iterations, async () =>
        {
            var context = NewContext("GET", "/demo/rate-limit", metadata: metadata);
            context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");
            await middleware.InvokeAsync(context, limiter, new StaticCurrentUser(TestUser), new StaticClientInfo(null),
                new StaticOptionsMonitor<RateLimitOptions>(new RateLimitOptions()));
        });

        Assert.Equal(annotated ? iterations + WarmupIterations : 0, limiter.Count);
        WriteMetric(annotated ? "RateLimit 标注端点" : "RateLimit 未标注透传", measurement);
    }

    [Fact]
    public async Task ClientId_多规则策略匹配应输出吞吐与分配()
    {
        var paths = Enumerable.Range(0, 64).Select(index => $"/p{index}/**").ToArray();
        var ips = Enumerable.Range(0, 64).Select(index => $"10.{index}.0.0/16").ToArray();
        var reader = new StaticClientPolicyReader(new ClientPolicy("client-a", true, paths, ips));
        await using var provider = new ServiceCollection().AddSingleton<IClientPolicyReader>(reader).BuildServiceProvider();
        var middleware = new ClientIdCheckMiddleware(_ => Task.CompletedTask, NullLogger<ClientIdCheckMiddleware>.Instance,
            Options.Create(new ClientCheckOptions()));

        var measurement = await MeasureAsync(2_000, async () =>
        {
            var context = NewContext("GET", "/p63/data");
            context.RequestServices = provider;
            context.Connection.RemoteIpAddress = IPAddress.Parse("10.63.1.2");
            context.Request.Headers[TokenConstants.ClientId] = "client-a";
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(TokenConstants.ClientIdClaim, "client-a")], "test"));
            await middleware.InvokeAsync(context, new StaticClientInfo(null));
        });

        Assert.Equal(2_010, reader.Count);
        WriteMetric("ClientId 策略匹配 paths=64 cidrs=64", measurement);
    }

    [Fact]
    public async Task CurrentUserScope_登录请求应输出热路径吞吐()
    {
        var middleware = new CurrentUserScopeMiddleware(_ => Task.CompletedTask);

        var measurement = await MeasureAsync(10_000, async () =>
        {
            var context = NewContext("GET", "/demo/scope");
            context.Items[TokenConstants.LoginUserKey] = TestUser;
            await middleware.InvokeAsync(context);
            Assert.Null(CurrentUserAmbient.Current);
        });

        WriteMetric("CurrentUserScope 登录请求", measurement);
    }

    private static DefaultHttpContext NewContext(string method, string path, byte[]? body = null, object[]? metadata = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        if (body is not null)
        {
            context.Request.ContentType = "application/json; charset=utf-8";
            context.Request.ContentLength = body.Length;
            context.Request.Body = new MemoryStream(body, writable: false);
        }

        if (metadata is not null)
        {
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "performance-test"));
        }

        return context;
    }

    private static async Task<string> ReadRequestBodyAsync(HttpContext context)
    {
        context.Request.Body.Position = 0;
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    private static string ReadResponse(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, Encoding.UTF8, leaveOpen: true);
        return reader.ReadToEnd();
    }

    private static string CreateXssPayload(int itemCount, bool dirty)
        => JsonSerializer.Serialize(new
        {
            items = Enumerable.Range(0, itemCount).Select(index => new
            {
                id = index,
                text = dirty && index % 20 == 0
                    ? $"<script>alert({index})</script>{new string('x', 48)}"
                    : new string('x', 64)
            })
        });

    private static string CreateJsonPayload(int targetBytes, string marker)
    {
        var padding = new string('x', Math.Max(16, targetBytes / 2 - marker.Length - 32));
        return JsonSerializer.Serialize(new { marker, text = padding, token = "tkn-performance" });
    }

    private const string AesKey = "0123456789abcdef0123456789abcdef";

    private static string EncryptAes(string plain, string key)
    {
        using var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(key);
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        var bytes = Encoding.UTF8.GetBytes(plain);
        return Convert.ToBase64String(encryptor.TransformFinalBlock(bytes, 0, bytes.Length));
    }

    private static string DecryptAes(string cipher, string key)
    {
        using var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(key);
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var decryptor = aes.CreateDecryptor();
        var bytes = Convert.FromBase64String(cipher);
        return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(bytes, 0, bytes.Length));
    }

    private static string EncryptKeyHeader(string aesKey, string publicKey)
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
        var plain = Convert.ToBase64String(Encoding.UTF8.GetBytes(aesKey));
        return Convert.ToBase64String(rsa.Encrypt(Encoding.UTF8.GetBytes(plain), RSAEncryptionPadding.Pkcs1));
    }

    private static string DecryptKeyHeader(string header, string privateKey)
    {
        using var rsa = RSA.Create();
        rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKey), out _);
        var plain = rsa.Decrypt(Convert.FromBase64String(header), RSAEncryptionPadding.Pkcs1);
        return Encoding.UTF8.GetString(Convert.FromBase64String(Encoding.UTF8.GetString(plain)));
    }

    private static async Task<Measurement> MeasureAsync(int iterations, Func<Task> action)
    {
        for (var index = 0; index < Math.Min(WarmupIterations, iterations); index++)
        {
            await action();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var started = Stopwatch.GetTimestamp();
        for (var index = 0; index < iterations; index++)
        {
            await action();
        }

        var elapsed = Stopwatch.GetElapsedTime(started);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        return new Measurement(elapsed, allocated, iterations);
    }

    private void WriteMetric(string scenario, Measurement measurement)
    {
        var megabytes = measurement.AllocatedBytes / (1024d * 1024d);
        output.WriteLine($"{scenario}: ops={measurement.Operations}, elapsed={measurement.Elapsed.TotalMilliseconds:F1} ms, " +
                         $"throughput={measurement.Operations / measurement.Elapsed.TotalSeconds:F0} ops/s, " +
                         $"allocated={megabytes:F1} MiB, allocated/op={measurement.AllocatedBytes / measurement.Operations / 1024d:F1} KiB");
    }

    private sealed record Measurement(TimeSpan Elapsed, long AllocatedBytes, int Operations);

    private sealed class CryptoKeys
    {
        public static readonly CryptoKeys Instance = Create();

        private CryptoKeys(string privateKey, string publicKey)
        {
            PrivateKey = privateKey;
            PublicKey = publicKey;
        }

        public string PrivateKey { get; }
        public string PublicKey { get; }

        private static CryptoKeys Create()
        {
            using var rsa = RSA.Create(2048);
            return new CryptoKeys(
                Convert.ToBase64String(rsa.ExportPkcs8PrivateKey()),
                Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()));
        }
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = value;
        public T Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class StaticCurrentUser(LoginUser? user) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = user;
    }

    private sealed class StaticClientInfo(string? ip) : IClientInfo
    {
        public string? Ip { get; } = ip;
        public string? Browser => null;
        public string? Os => null;
    }

    private sealed class CountingPublisher : IPublisher
    {
        public int Count { get; private set; }

        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification
        {
            Count++;
            return ValueTask.CompletedTask;
        }

        public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class NoopCache(bool acquire) : ICacheStore
    {
        public int AcquireCount { get; private set; }

        public Task<bool> SetIfNotExistsAsync<T>(string key, T value, TimeSpan? expiry = null,
            CancellationToken ct = default)
        {
            AcquireCount++;
            return Task.FromResult(acquire);
        }

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, T>> GetManyAsync<T>(IReadOnlyCollection<string> keys,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task SetManyAsync<T>(IReadOnlyDictionary<string, T> values, TimeSpan? expiry = null,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> RemoveAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RemoveByPatternAsync(string pattern, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<long> IncrementAsync(string key, TimeSpan? expiry = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<T?> TakeAsync<T>(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetAddAsync(string key, string member, TimeSpan? expiry = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task SetRemoveAsync(string key, string member, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> SetMembersAsync(string key, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class StaticRateLimiter(bool allowed) : IRateLimiter
    {
        public int Count { get; private set; }

        public Task<bool> TryAcquireAsync(string key, TimeSpan window, int limit, CancellationToken ct = default)
        {
            Count++;
            return Task.FromResult(allowed);
        }
    }

    private sealed class StaticClientPolicyReader(ClientPolicy? policy) : IClientPolicyReader
    {
        public int Count { get; private set; }

        public Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
        {
            Count++;
            return Task.FromResult(policy);
        }
    }
}
