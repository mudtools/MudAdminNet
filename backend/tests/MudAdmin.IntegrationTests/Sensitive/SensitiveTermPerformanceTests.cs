using System.Diagnostics;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.Serialization.SensitiveTerms;
using MudAdmin.Application.System.Ports;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.Sensitive;

[Trait("Category", "Performance")]
public sealed class SensitiveTermPerformanceTests(ITestOutputHelper output) : IDisposable
{
    private const int WarmupIterations = 10;
    private const string FirstTerm = "通信工程";
    private const string FirstAlias = "#TXGC#";
    private static readonly byte[] FirstAliasBytes = Encoding.UTF8.GetBytes(FirstAlias);

    public void Dispose()
    {
        CurrentUserAmbient.Clear();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(1, 2_048, 300)]
    [InlineData(64, 16_384, 120)]
    [InlineData(512, 131_072, 30)]
    public async Task 响应脱敏_不同规则与报文规模应输出吞吐(int ruleCount, int targetBytes, int iterations)
    {
        SetUser();
        var ruleSet = CreateRules(ruleCount);
        var payload = Encoding.UTF8.GetBytes(CreateResponsePayload(targetBytes, FirstTerm));
        var middleware = NewMiddleware(payload);
        var provider = new StaticProvider(ruleSet);
        var matched = 0;

        var measurement = await MeasureAsync(iterations, async () =>
        {
            var result = await InvokeResponseAsync(middleware, provider);
            if (result.Matched)
            {
                matched++;
            }
        });

        Assert.Equal(iterations + WarmupIterations, matched);
        Assert.True(measurement.Elapsed < TimeSpan.FromSeconds(45),
            $"响应脱敏压力用例超时：{measurement.Elapsed.TotalSeconds:F2}s");
        WriteMetric($"响应脱敏 rules={ruleCount} bytes={payload.Length}", measurement);
    }

    [Fact]
    public async Task 未命中大响应_应分别输出匹配器构建与字节探测成本()
    {
        SetUser();
        var ruleSet = CreateRules(512);
        var payload = Encoding.UTF8.GetBytes(CreateResponsePayload(256 * 1024, "普通文本", includeSensitive: false));
        var matcher = TermAliasMatcher.Create(ruleSet.AllRules.Select(static rule => (rule.Term, rule.Alias)));
        var middleware = NewMiddleware(payload);
        var provider = new StaticProvider(ruleSet);

        var build = Measure(200, () =>
        {
            _ = TermAliasMatcher.Create(ruleSet.AllRules.Select(static rule => (rule.Term, rule.Alias)));
            _ = TermAliasMatcher.Create(ruleSet.AllRules.Select(static rule => (rule.Term, rule.Term)));
            _ = TermAliasMatcher.Create(ruleSet.AllRules.Select(static rule => (rule.Alias, rule.Term)));
        });
        var probe = Measure(2_000, () => matcher.MayMatch(payload));
        var matched = 0;
        var middlewareMeasurement = await MeasureAsync(100, async () =>
        {
            var result = await InvokeResponseAsync(middleware, provider);
            if (result.Matched)
            {
                matched++;
            }
        });

        Assert.Equal(0, matched);
        Assert.True(build.Elapsed < TimeSpan.FromSeconds(45), $"匹配器构建超时：{build.Elapsed.TotalSeconds:F2}s");
        Assert.True(probe.Elapsed < TimeSpan.FromSeconds(45), $"字节探测超时：{probe.Elapsed.TotalSeconds:F2}s");
        Assert.True(middlewareMeasurement.Elapsed < TimeSpan.FromSeconds(45),
            $"未命中响应压力用例超时：{middlewareMeasurement.Elapsed.TotalSeconds:F2}s");
        WriteMetric("匹配器构建 rules=512", build);
        WriteMetric("字节探测 rules=512 bytes=" + payload.Length, probe);
        WriteMetric("未命中响应 rules=512 bytes=" + payload.Length, middlewareMeasurement);
    }

    [Fact]
    public void 请求还原_大JSON应输出吞吐与分配()
    {
        var ruleSet = CreateRules(256);
        var restoreMatcher = TermAliasMatcher.Create(ruleSet.AllRules.Select(static rule => (rule.Alias, rule.Term)));
        var guardMatcher = TermAliasMatcher.Create(ruleSet.AllRules.Select(static rule => (rule.Term, rule.Term)));
        var payload = Encoding.UTF8.GetBytes(CreateRequestPayload(2_000, FirstAlias));
        Assert.True(SensitiveTermJsonRewriter.TryRestoreJson(payload, restoreMatcher, guardMatcher,
            out var expected, out var guardHit));
        Assert.NotNull(expected);
        Assert.False(guardHit);

        var measurement = Measure(100, () =>
        {
            SensitiveTermJsonRewriter.TryRestoreJson(payload, restoreMatcher, guardMatcher, out _, out _);
        });

        Assert.True(measurement.Elapsed < TimeSpan.FromSeconds(45),
            $"请求还原压力用例超时：{measurement.Elapsed.TotalSeconds:F2}s");
        WriteMetric("请求还原 rules=256 bytes=" + payload.Length, measurement);
    }

    [Fact]
    public async Task 请求中间件_大JSON应输出吞吐与分配()
    {
        SetUser();
        var ruleSet = CreateRules(256);
        var payload = Encoding.UTF8.GetBytes(CreateRequestPayload(2_000, FirstAlias));
        var provider = new StaticProvider(ruleSet);
        var middleware = new SensitiveTermMiddleware(async context =>
        {
            await context.Request.Body.CopyToAsync(Stream.Null, context.RequestAborted);
            await context.Response.WriteAsync("{}", context.RequestAborted);
        }, new SensitiveTermMatcherSelector(TimeProvider.System),
            new SensitiveTermRequestRewriter(NullLogger<SensitiveTermRequestRewriter>.Instance),
            new SensitiveTermResponseRewriter(NullLogger<SensitiveTermResponseRewriter>.Instance));

        var measurement = await MeasureAsync(100, async () =>
        {
            using var responseBody = new MemoryStream();
            var context = new DefaultHttpContext();
            context.Request.Path = "/demo/performance";
            context.Request.Method = HttpMethods.Post;
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = payload.Length;
            context.Request.Body = new MemoryStream(payload, writable: false);
            context.Response.Body = responseBody;
            context.Response.ContentType = "application/json; charset=utf-8";

            await middleware.InvokeAsync(context, provider);

            Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        });

        Assert.True(measurement.Elapsed < TimeSpan.FromSeconds(45),
            $"请求中间件压力用例超时：{measurement.Elapsed.TotalSeconds:F2}s");
        WriteMetric("请求中间件 rules=256 bytes=" + payload.Length, measurement);
    }

    [Fact]
    public async Task 并发响应脱敏_应保持正确性与吞吐()
    {
        SetUser();
        var ruleSet = CreateRules(64);
        var payload = Encoding.UTF8.GetBytes(CreateResponsePayload(8_192, FirstTerm));
        var middleware = NewMiddleware(payload);
        var provider = new StaticProvider(ruleSet);
        const int workers = 16;
        const int iterationsPerWorker = 50;

        var measurement = await MeasureAsync(workers * iterationsPerWorker,
            async () => { await InvokeResponseAsync(middleware, provider); }, workers,
            async worker =>
            {
                for (var index = 0; index < iterationsPerWorker; index++)
                {
                    var result = await InvokeResponseAsync(middleware, provider);
                    if (!result.Matched)
                    {
                        return false;
                    }
                }
                return true;
            });

        Assert.True(measurement.Elapsed < TimeSpan.FromSeconds(60),
            $"并发响应脱敏压力用例超时：{measurement.Elapsed.TotalSeconds:F2}s");
        WriteMetric($"并发响应脱敏 workers={workers} bytes={payload.Length}", measurement);
    }

    private static SensitiveTermMiddleware NewMiddleware(byte[] response)
        => new(context => context.Response.Body.WriteAsync(response, context.RequestAborted).AsTask(),
            new SensitiveTermMatcherSelector(TimeProvider.System),
            new SensitiveTermRequestRewriter(NullLogger<SensitiveTermRequestRewriter>.Instance),
            new SensitiveTermResponseRewriter(NullLogger<SensitiveTermResponseRewriter>.Instance));

    private static async Task<(int Length, bool Matched)> InvokeResponseAsync(
        SensitiveTermMiddleware middleware, ISensitiveTermRuleSetProvider provider)
    {
        using var body = new MemoryStream();
        var context = new DefaultHttpContext();
        context.Request.Path = "/demo/performance";
        context.Response.Body = body;
        context.Response.ContentType = "application/json; charset=utf-8";

        await middleware.InvokeAsync(context, provider);

        var span = body.GetBuffer().AsSpan(0, (int)body.Length);
        return ((int)body.Length, span.IndexOf(FirstAliasBytes) >= 0);
    }

    private static SensitiveTermRuleSet CreateRules(int count)
        => SensitiveTermRuleSet.FromSnapshots(Enumerable.Range(0, count).Select(index =>
            new SensitiveTermRuleSnapshot(index + 1, index == 0 ? FirstTerm : $"敏感词{index:D4}",
                index == 0 ? FirstAlias : $"#SENSITIVE_{index:D4}#", true, null, null, null, null)));

    private static string CreateResponsePayload(int targetBytes, string term, bool includeSensitive = true)
    {
        var padding = new string('x', 96);
        var itemCount = Math.Max(1, targetBytes / 180);
        var items = Enumerable.Range(0, itemCount)
            .Select(index => new
            {
                id = index,
                text = includeSensitive && index % 17 == 0 ? $"{term}-{padding}" : $"ordinary-{padding}",
            });
        return JsonSerializer.Serialize(new { items });
    }

    private static string CreateRequestPayload(int itemCount, string alias)
        => JsonSerializer.Serialize(new
        {
            items = Enumerable.Range(0, itemCount).Select(index => new
            {
                id = index,
                text = index % 10 == 0 ? $"{alias}-{new string('y', 48)}" : new string('z', 64),
            }),
        });

    private static void SetUser()
        => CurrentUserAmbient.Set(new LoginUser
        {
            UserId = 5,
            RolePermission = new HashSet<string>(),
            MenuPermission = new HashSet<string>(),
        });

    private static async Task<Measurement> MeasureAsync(int iterations, Func<Task> action)
        => await MeasureAsync(iterations, action, 1, async _ =>
        {
            for (var index = 0; index < iterations; index++)
            {
                await action();
            }

            return true;
        });

    private static async Task<Measurement> MeasureAsync(int iterations, Func<Task> action, int workers,
        Func<int, Task<bool>> workerAction)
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
        var tasks = Enumerable.Range(0, workers).Select(workerAction).ToArray();
        var results = await Task.WhenAll(tasks);
        var elapsed = Stopwatch.GetElapsedTime(started);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;

        Assert.All(results, Assert.True);
        return new Measurement(elapsed, allocated, iterations);
    }

    private static Measurement Measure(int iterations, Action action)
    {
        for (var index = 0; index < Math.Min(WarmupIterations, iterations); index++)
        {
            action();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var started = Stopwatch.GetTimestamp();
        for (var index = 0; index < iterations; index++)
        {
            action();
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

    private sealed class StaticProvider(SensitiveTermRuleSet ruleSet) : ISensitiveTermRuleSetProvider
    {
        public ValueTask<SensitiveTermRuleSet> GetAsync(CancellationToken ct = default)
            => ValueTask.FromResult(ruleSet);
    }
}
