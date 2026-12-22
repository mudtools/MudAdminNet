using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

using KnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.Indexing;

/// <summary>
/// 索引 digest（docs/需求说明-06-AI知识库.md /）：
/// 抽取生效值（流水线版本、OCR 模型规格、版面/方向/展平/印章开关、页数/DPI）任一变化都必须改变摘要，
/// 否则改配置后重索引会静默复用旧分段。
/// </summary>
public sealed class AiKnowledgeIndexDigestTests
{
    private static readonly byte[] Content = "知识文档正文"u8.ToArray();

    [Fact]
    public void 相同输入应得到相同摘要()
    {
        var knowledge = Knowledge();

        var first = Digest(Content, knowledge, new AiRagOptions());
        var second = Digest(Content, knowledge, new AiRagOptions());

        Assert.Equal(first, second);
    }

    [Fact]
    public void 内容变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest("另一篇正文"u8.ToArray(), knowledge, new AiRagOptions());

        Assert.NotEqual(baseline, changed);
    }

    [Theory]
    [InlineData("Tiny")]
    [InlineData("Medium")]
    public void OCR模型规格变化应改变摘要(string modelSize)
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { OcrModelSize = modelSize });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 版面分析开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { LayoutAnalysisEnabled = false });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 方向校正开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { OrientationCorrectionEnabled = false });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 展平开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { UnwarpEnabled = true });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 印章识别开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { SealRecognitionEnabled = false });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 解析档位变化应改变摘要()
    {
        var knowledge = Knowledge();

        var basic = Digest(Content, knowledge, new AiRagOptions(), AiKnowledgeOcrMode.Basic);
        var enhanced = Digest(Content, knowledge, new AiRagOptions(), AiKnowledgeOcrMode.Enhanced);
        var vision = Digest(Content, knowledge, new AiRagOptions(), AiKnowledgeOcrMode.Vision);

        Assert.NotEqual(basic, enhanced);
        Assert.NotEqual(enhanced, vision);
    }

    [Fact]
    public void 表格行粒度变化应改变摘要()
    {
        var baselineKnowledge = Knowledge();
        var changedKnowledge = Knowledge();
        changedKnowledge.ChangeTableRowsPerChunk(2);

        var baseline = Digest(Content, baselineKnowledge, new AiRagOptions());
        var changed = Digest(Content, changedKnowledge, new AiRagOptions());

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 摘要开关变化应改变摘要()
    {
        var knowledge = Knowledge();

        var baseline = Digest(Content, knowledge, new AiRagOptions());
        var changed = Digest(Content, knowledge, new AiRagOptions { AutoSummary = true });

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void 分块参数模型变化应改变摘要()
    {
        var knowledge = Knowledge();
        var baseline = Digest(Content, knowledge, new AiRagOptions());

        var changed = new[]
        {
            new AiRagOptions { ChunkOverlappedPercent = 20 },
            new AiRagOptions { ChunkDelimiters = ["#"] },
            new AiRagOptions { ChunkChildrenDelimiters = ["#"] },
            new AiRagOptions { TableContextSize = 16 },
            new AiRagOptions { ImageContextSize = 16 }
        };

        Assert.All(changed, options => Assert.NotEqual(baseline, Digest(Content, knowledge, options)));

        // 解析档、附件索引开关与多模态引用开关都是 digest 输入：任一变化必须令旧摘要失配。
        Assert.NotEqual(baseline, Digest(Content, knowledge, new AiRagOptions(),
            parseInputs: new IndexDigest.DocumentParseInputs("mineru", true)));
        Assert.NotEqual(baseline, Digest(Content, knowledge, new AiRagOptions(),
            parseInputs: new IndexDigest.DocumentParseInputs("local", false)));
        Assert.NotEqual(baseline, Digest(Content, knowledge,
            new AiRagOptions { MediaRefsEnabled = true }));
    }

    private static string Digest(ReadOnlySpan<byte> content, KnowledgeRow knowledge, AiRagOptions rag,
        string? ocrMode = null, IndexDigest.DocumentParseInputs? parseInputs = null)
        => IndexDigest.ComputeIndexDigest(content, knowledge, ocrMode ?? AiKnowledgeOcrMode.Default, rag,
            parseInputs ?? new IndexDigest.DocumentParseInputs("local", true));

    private static KnowledgeRow Knowledge()
        => KnowledgeRow.Create("测试库", null, "embedding-model", 1, "KB0001");
}
