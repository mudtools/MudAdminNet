using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Formats;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Documents.Extraction;

public sealed class HtmlJsonlFormatExtractorTests
{
    private static readonly DocumentExtractionLimits Limits = new(10_000, 100);

    [Fact]
    public async Task HTML优先取article主体并保留标题层级()
    {
        var html = """
            <html><head><title>帮助中心</title></head>
            <body><nav>首页 | 关于</nav>
              <article><h1>退款</h1><p>联系在线客服</p><h2>时效</h2><p>3 个工作日内</p></article>
            </body></html>
            """;

        var result = await new HtmlFormatExtractor().ExtractAsync(u8(html), "help.html", Limits, default);

        Assert.True(result.Success);
        Assert.Contains("帮助中心", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("首页 | 关于", result.Text, StringComparison.Ordinal);
        Assert.Contains("退款", result.Text, StringComparison.Ordinal);
        Assert.Equal(1, result.Sections[0].HeadingLevel);
    }

    [Fact]
    public async Task HTML无article时退回整篇并剥离注释与实体()
    {
        var html = "<html><body><!-- 广告 --><main>主内容 &lt;重要&gt;</main></body></html>";

        var result = await new HtmlFormatExtractor().ExtractAsync(u8(html), "page.htm", Limits, default);

        Assert.True(result.Success);
        Assert.Contains("主内容 <重要>", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("广告", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JSONL按默认白名单顺序拼接字段()
    {
        var jsonl = "{\"title\":\"条款一\",\"content\":\"正文一\",\"note\":\"忽略\"}\n" +
                    "{\"content\":\"正文二\",\"title\":\"条款二\"}";

        var result = await CreateJsonlExtractor().ExtractAsync(u8(jsonl), "chunks.jsonl", Limits, default);

        Assert.True(result.Success);
        Assert.Equal(2, result.Sections.Count);
        Assert.Equal("条款一 正文一", result.Sections[0].Text);
        Assert.Equal("条款二 正文二", result.Sections[1].Text);
    }

    [Fact]
    public async Task JSONL字段白名单可配置且跳过非字符串结构()
    {
        var options = Options.Create(new AiOptions
        {
            Rag = new AiRagOptions { JsonlFieldWhitelist = ["answer", "meta"] }
        });
        var jsonl = "{\"question\":\"如何退款\",\"answer\":\"联系客服\",\"meta\":[\"A\",\"B\"],\"id\":7}";

        var result = await new JsonlFormatExtractor(options).ExtractAsync(u8(jsonl), "faq.ndjson", Limits, default);

        Assert.True(result.Success);
        Assert.Equal("联系客服 A B", Assert.Single(result.Sections).Text);
    }

    [Fact]
    public async Task JSONL坏行跳过且全部坏行返回未包含可提取文本()
    {
        var mixed = await CreateJsonlExtractor().ExtractAsync(
            u8("{\"text\":\"好的\"}\n不是 JSON\n\n"), "a.jsonl", Limits, default);
        Assert.True(mixed.Success);
        Assert.Equal("好的", Assert.Single(mixed.Sections).Text);

        var broken = await CreateJsonlExtractor().ExtractAsync(u8("不是 JSON\n仍然不是"), "b.jsonl", Limits, default);
        Assert.False(broken.Success);
        Assert.Equal("文件未包含可提取的文本", broken.Error);
    }

    private static JsonlFormatExtractor CreateJsonlExtractor()
        => new(Options.Create(new AiOptions()));

    private static byte[] u8(string text) => System.Text.Encoding.UTF8.GetBytes(text);
}
