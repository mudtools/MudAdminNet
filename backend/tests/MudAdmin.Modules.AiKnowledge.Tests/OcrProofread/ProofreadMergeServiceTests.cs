using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

namespace MudAdmin.Modules.AiKnowledge.Tests.OcrProofread;

/// <summary>
/// 重跑保留人工校对的页内三方合并：机器未变幂等、机器改进自动受益、剔除误伤防护、LCS 错位与孤儿编辑。
/// </summary>
public sealed class ProofreadMergeServiceTests
{
    [Fact]
    public void 机器未变时应原样保留全部人工编辑且结果幂等()
    {
        var lines = Lines(
            ("g0l0", "标题"),
            ("g0l1", "第一行"),
            ("g0l2", "要剔除的乱码 A 6 7"),
            ("g0l3", "最后一行"));
        var published = new[]
        {
            LineItem("g0", ["g0l0"], "标题"),
            LineItem("g0", ["g0l1", "g0l2"], "第一行与最后一行合并文本"),
            LineItem("g0", [], "人工补录行")
        };

        var merged = ProofreadMergeService.Merge(lines, published, lines);

        Assert.Equal(3, merged.Items.Count);
        var expected = new[] { "标题", "第一行与最后一行合并文本", "人工补录行" };
        Assert.Equal(expected, merged.Items.Select(item => item.Text));
        Assert.All(merged.Items, item => Assert.False(item.NeedsReview));
        Assert.Equal(0, merged.OrphanEditCount);
    }

    [Fact]
    public void 机器改进未改行时应采用新机器文本并重指向新基线行号()
    {
        var baseLines = Lines(("g0l0", "质量检六"), ("g0l1", "周围文字"));
        var theirsLines = Lines(("g0l0x", "质量检六"), ("g0l1x", "周围文字正确"));
        var published = new[]
        {
            LineItem("g0", ["g0l0"], "质量检验"),
            LineItem("g0", ["g0l1"], "周围文字", modified: false)
        };

        var merged = ProofreadMergeService.Merge(baseLines, published, theirsLines);

        Assert.Equal(2, merged.Items.Count);
        Assert.Equal("质量检验", merged.Items[0].Text);
        Assert.Equal(["g0l0x"], merged.Items[0].OriginLineIds);
        Assert.True(merged.Items[0].Modified);
        Assert.Equal("周围文字正确", merged.Items[1].Text);
        Assert.Equal(["g0l1x"], merged.Items[1].OriginLineIds);
        Assert.False(merged.Items[1].Modified);
    }

    [Fact]
    public void 剔除行在新机器结果中变成正常文本时不应继续被剔除()
    {
        var baseLines = Lines(("g0l0", "前文"), ("g0l1", "A 6 7"), ("g0l2", "后文"));
        var theirsLines = Lines(("g0l0", "前文"), ("g0l1", "质量检验"), ("g0l2", "后文"));
        var published = new[]
        {
            LineItem("g0", ["g0l0"], "前文", modified: false),
            LineItem("g0", ["g0l2"], "后文", modified: false)
        };

        var merged = ProofreadMergeService.Merge(baseLines, published, theirsLines);

        Assert.Contains(merged.Items, item => item.Text == "质量检验");
        Assert.DoesNotContain(merged.Items, item => item.Text == "A 6 7");
    }

    [Fact]
    public void 机器增删行导致错位时仍应对齐稳定行并放行新增行()
    {
        var baseLines = Lines(("g0l0", "A"), ("g0l1", "B"), ("g0l2", "C"));
        var theirsLines = Lines(("g0l0", "A"), ("g0l1", "X"), ("g0l2", "B"), ("g0l3", "C"));
        var published = new[]
        {
            LineItem("g0", ["g0l0"], "A", modified: false),
            LineItem("g0", ["g0l1"], "B", modified: false),
            LineItem("g0", ["g0l2"], "C", modified: false)
        };

        var merged = ProofreadMergeService.Merge(baseLines, published, theirsLines);

        var expected = new[] { "A", "X", "B", "C" };
        Assert.Equal(expected, merged.Items.Select(item => item.Text));
    }

    [Fact]
    public void 旧行彻底消失时应标记待复核且连续两次合并不重复插入()
    {
        var baseLines = Lines(("g0l0", "A"), ("g0l1", "B"), ("g0l2", "C"));
        var theirsLines = Lines(("g0l0", "A"), ("g0l2", "C"));
        var published = new[]
        {
            LineItem("g0", ["g0l0"], "A", modified: false),
            LineItem("g0", ["g0l1"], "B修改"),
            LineItem("g0", ["g0l2"], "C", modified: false)
        };

        var first = ProofreadMergeService.Merge(baseLines, published, theirsLines);
        Assert.Equal(1, first.OrphanEditCount);
        var orphan = first.Items.Single(item => item.Text == "B修改");
        Assert.True(orphan.NeedsReview);
        Assert.Empty(orphan.OriginLineIds);

        var second = ProofreadMergeService.Merge(baseLines, first.Items, theirsLines);
        Assert.Equal(0, second.OrphanEditCount);
        Assert.Single(second.Items, item => item.Text == "B修改");
    }

    private static List<AiKnowledgeOcrBaselineLine> Lines(params (string Id, string Text)[] entries)
        => entries.Select((entry, index) =>
            new AiKnowledgeOcrBaselineLine(entry.Id, entry.Text, 10, 20 + index * 30, 210,
                20 + index * 30 + 18, 0.9)).ToList();

    private static AiKnowledgeOcrProofreadItem LineItem(string groupKey, string[] originLineIds, string text,
        bool modified = true)
        => new("line", groupKey, originLineIds, text, 10, null, 210, null, 0.9,
            "manual", modified, false, null, false);
}
