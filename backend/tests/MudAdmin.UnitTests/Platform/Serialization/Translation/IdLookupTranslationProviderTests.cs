using MudAdmin.Infrastructure.Abstractions.Translation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Platform.Serialization.Translation;
using MudAdmin.Platform.Serialization.Translation.Providers;
using MudAdmin.SharedKernel.Attributes;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Serialization.Translation;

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
