using MudAdmin.Infrastructure.Abstractions.Translation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Platform.Serialization.Translation;
using MudAdmin.Platform.Serialization.Translation.Providers;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.UnitTests;

/// <summary>翻译派发服务：按类型键路由到翻译实现（对应源 translationMap 查找语义）</summary>
public class TranslationServiceTests
{
    private sealed class StubProvider(string typeKey) : TranslationProviderBase
    {
        public List<string> SingleCalls { get; } = [];

        public List<(string? Other, string[] Sources)> BatchCalls { get; } = [];

        public override string TypeKey => typeKey;

        public override Task<string?> TranslateAsync(string source, string? other, CancellationToken ct = default)
        {
            SingleCalls.Add(source);
            return Task.FromResult<string?>($"tr:{source}");
        }

        public override Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(
            IReadOnlyCollection<string> sources, string? other, CancellationToken ct = default)
        {
            BatchCalls.Add((other, [.. sources]));
            var result = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                result[source] = $"batch:{source}";
            }
            return Task.FromResult<IReadOnlyDictionary<string, string?>>(result);
        }
    }

    private static TranslationService Create(params ITranslationProvider[] providers)
        => new(providers, NullLogger<TranslationService>.Instance);

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add(formatter(state, exception));
    }

    [Fact]
    public async Task 应按类型键派发到对应实现()
    {
        var provider = new StubProvider("custom");
        var service = Create(provider);

        var result = await service.TranslateAsync("custom", "1");

        Assert.Equal("tr:1", result);
        Assert.Equal(["1"], provider.SingleCalls);
    }

    [Fact]
    public async Task 未注册的类型键应返回空而不抛异常()
    {
        var service = Create(new StubProvider("custom"));

        Assert.Null(await service.TranslateAsync("unknown", "1"));
        Assert.Empty(await service.TranslateBatchAsync("unknown", ["1"]));
    }

    [Fact]
    public async Task 空源值不应调用实现()
    {
        var provider = new StubProvider("custom");
        var service = Create(provider);

        Assert.Null(await service.TranslateAsync("custom", null));
        Assert.Null(await service.TranslateAsync("custom", string.Empty));
        Assert.Empty(provider.SingleCalls);
    }

    [Fact]
    public async Task 批量翻译应透传附加参数与值集合()
    {
        var provider = new StubProvider("custom");
        var service = Create(provider);

        var result = await service.TranslateBatchAsync("custom", ["1", "2"], "sys_user_gender");

        Assert.Equal("batch:2", result["2"]);
        var batch = Assert.Single(provider.BatchCalls);
        Assert.Equal("sys_user_gender", batch.Other);
        Assert.Equal(2, batch.Sources.Length);
    }

    [Fact]
    public async Task 未注册的类型键只告警一次()
    {
        var logger = new RecordingLogger<TranslationService>();
        var service = new TranslationService([new StubProvider("custom")], logger);
        // 静态去重集合跨用例共享，用随机键隔离
        var typeKey = "unknown_" + Guid.NewGuid().ToString("N");

        await service.TranslateBatchAsync(typeKey, ["1"]);
        await service.TranslateBatchAsync(typeKey, ["2"]);

        Assert.Single(logger.Entries);
    }

    [Fact]
    public void 内置翻译类型枚举必须都有唯一类型键()
    {
        var keys = Enum.GetValues<TranslationType>().Select(type => type.ToKey()).ToList();

        Assert.DoesNotContain(keys, string.IsNullOrWhiteSpace);
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
    }
}

/// <summary>逗号分隔 ID 解析与译文拼接（对应源 parseLongIds / joinMappedValues）</summary>
public class TranslationIdsTests
{
    [Fact]
    public void 应解析逗号分隔多值并忽略非法片段()
    {
        Assert.Equal([1L, 2L], TranslationIds.Parse("1, 2 ,x,2"));
        Assert.Equal([7L], TranslationIds.Parse("7"));
        Assert.Empty(TranslationIds.Parse("  "));
        Assert.Empty(TranslationIds.Parse(null));
    }

    [Fact]
    public void 应按原顺序拼接译文并跳过未命中的项()
    {
        var values = new Dictionary<long, string?> { [1] = "甲", [2] = "乙" };

        Assert.Equal("乙,甲", TranslationIds.Join([2L, 1L], values));
        Assert.Equal("甲", TranslationIds.Join([1L, 3L], values));
        Assert.Null(TranslationIds.Join([3L], values));
        Assert.Null(TranslationIds.Join([], values));
    }
}

/// <summary>ID 型翻译实现的批量取数与多值契约</summary>
public class IdLookupTranslationProviderTests
{
    private sealed class StubIdProvider(Dictionary<long, string?> values)
        : IdLookupTranslationProvider(new MemoryCacheStore(),
            Options.Create(new TranslationCacheOptions { Enabled = false }),
            NullLogger<IdLookupTranslationProvider>.Instance)
    {
        public int LoadCount { get; private set; }

        public List<long> LoadedIds { get; } = [];

        public override string TypeKey => "stub_id";

        protected override Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
            CancellationToken ct)
        {
            LoadCount++;
            LoadedIds.AddRange(ids);
            return Task.FromResult<IReadOnlyDictionary<long, string?>>(values);
        }
    }

    [Fact]
    public async Task 批量翻译应一次取数并拼接多值()
    {
        var provider = new StubIdProvider(new Dictionary<long, string?> { [1] = "甲", [2] = "乙" });

        var result = await provider.TranslateBatchAsync(["1", "2,1", "9"], null);

        Assert.Equal(1, provider.LoadCount);
        Assert.Equal([1L, 2L, 9L], provider.LoadedIds);
        Assert.Equal("甲", result["1"]);
        Assert.Equal("乙,甲", result["2,1"]);
        Assert.False(result.ContainsKey("9"));
    }

    [Fact]
    public async Task 单值翻译应复用批量取数()
    {
        var provider = new StubIdProvider(new Dictionary<long, string?> { [3] = "丙" });

        Assert.Equal("丙", await provider.TranslateAsync("3", null));
        Assert.Null(await provider.TranslateAsync("4", null));
        Assert.Equal(2, provider.LoadCount);
    }

    [Fact]
    public async Task 无有效ID时不应查询()
    {
        var provider = new StubIdProvider([]);

        var result = await provider.TranslateBatchAsync(["abc"], null);

        Assert.Empty(result);
        Assert.Equal(0, provider.LoadCount);
    }
}
