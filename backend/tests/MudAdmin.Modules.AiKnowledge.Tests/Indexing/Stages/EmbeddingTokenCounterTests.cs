using MudAdmin.Infrastructure.Abstractions.Text;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing.Stages;

public sealed class EmbeddingTokenCounterTests
{
    [Fact]
    public void 档位标签应区分真实分词资产缺失与通用降级()
    {
        Assert.Equal(EmbeddingTokenizerModes.Real,
            new EmbeddingTokenCount(10, EmbeddingTokenizerModes.Real).FallbackLabel);
        Assert.Equal(EmbeddingTokenizerModes.Asset,
            new EmbeddingTokenCount(10, EmbeddingTokenizerModes.Asset).FallbackLabel);
        Assert.Equal("fallback",
            new EmbeddingTokenCount(10, EmbeddingTokenizerModes.Heuristic).FallbackLabel);
        Assert.Equal("asset_missing",
            new EmbeddingTokenCount(10, EmbeddingTokenizerModes.Heuristic, "tokenizer_asset_missing:x").FallbackLabel);
        // 资产加载失败但回落到内置编码时词表口径已偏离模型卡声明，同样必须告警。
        Assert.Equal("asset_missing",
            new EmbeddingTokenCount(10, EmbeddingTokenizerModes.Real, "tokenizer_asset_missing:x").FallbackLabel);
    }

    [Fact]
    public void 未指定资产的未知模型应按通用降级计数()
    {
        var count = TokenCounter.CountWithMode("definitely-unknown-embedding-model", null, "中文文本");

        Assert.False(count.IsReal);
        Assert.Equal("fallback", count.FallbackLabel);
        Assert.Null(count.Detail);
    }

    [Fact]
    public void 指定词表资产但不可用应按资产缺失计数()
    {
        var count = TokenCounter.CountWithMode("o200k_base", "missing.tiktoken", "中文文本");

        Assert.Contains("tokenizer_asset_missing", count.Detail);
        Assert.Equal("asset_missing", count.FallbackLabel);
    }
}
