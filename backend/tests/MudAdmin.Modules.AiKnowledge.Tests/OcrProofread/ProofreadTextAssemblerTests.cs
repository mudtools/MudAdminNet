using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.OcrProofread;

/// <summary>
/// 人工行结果重建全文与片段：拼接契约、分组重放、锁定块、不可读页补录、媒体引用重映射与容量护栏。
/// </summary>
public sealed class ProofreadTextAssemblerTests
{
    private const int MaxChars = 1_000_000;

    [Fact]
    public void 改文本后全文应严格等于片段换行拼接且通过严格坐标分块()
    {
        var (pages, props, groups) = CreateBaseline();
        var payload = new[]
        {
            new AiKnowledgeOcrProofreadPagePayload(1, false,
            [
                LineItem(0, ["g0l0"], "第一章 总则（修订）", 20, 0.95),
                LineItem(1, ["g1l0"], "第一条 为了规范行为。", 60, 0.9),
                LineItem(2, ["g2l0"], "第二条 解释如下。", 90, 0.4, modified: false)
            ])
        };

        var assembled = ProofreadTextAssembler.Build(pages, props, groups, payload, null, [1], [], MaxChars);
        var result = assembled.Result;

        Assert.Equal(3, result.Sections.Count);
        Assert.Equal("第一章 总则（修订）", result.Sections[0].Text);
        Assert.Equal("第一条 为了规范行为。", result.Sections[1].Text);
        Assert.Equal(string.Join("\n", result.Sections.Select(section => section.Text)), result.Text);

        var chunker = new KnowledgeChunker(Options.Create(new AiRagOptions()));
        var chunks = chunker.ChunkDocument(result.Sections, result.Text);
        Assert.NotEmpty(chunks);
    }

    [Fact]
    public void 跨组移动行应按最终顺序切分为多个片段()
    {
        var (pages, props, groups) = CreateThreeGroupBaseline();
        var payload = new[]
        {
            new AiKnowledgeOcrProofreadPagePayload(1, true,
            [
                LineItem(1, ["g1l0"], "B1", 70, 0.9, modified: false),
                LineItem(0, ["g0l0"], "A1", 20, 0.9, modified: false),
                LineItem(1, ["g1l1"], "B2", 90, 0.9, modified: false),
                LineItem(0, ["g0l1"], "A2", 40, 0.9, modified: false)
            ])
        };

        var result = ProofreadTextAssembler.Build(pages, props, groups, payload, null, [1], [], MaxChars).Result;

        Assert.Equal(4, result.Sections.Count);
        var expected = new[] { "B1", "A1", "B2", "A2" };
        Assert.Equal(expected, result.Sections.Select(section => section.Text));
    }

    [Fact]
    public void 锁定表格未解锁时应原样保留且解锁转文本后应为正文()
    {
        var (pages, props, groups) = CreateTableBaseline();

        var locked = ProofreadTextAssembler.Build(pages, props, groups,
        [
            new AiKnowledgeOcrProofreadPagePayload(1, false, [LockedItem(0)])
        ], null, [1], [], MaxChars).Result;
        var lockedSection = Assert.Single(locked.Sections);
        Assert.Equal(DocumentSectionKind.Table, lockedSection.Kind);
        Assert.NotNull(lockedSection.Html);

        var converted = ProofreadTextAssembler.Build(pages, props, groups,
        [
            new AiKnowledgeOcrProofreadPagePayload(1, false,
            [
                LineItem(0, ["g0l0", "g0l1"], "表头 | 数据", 60, 0.8)
            ])
        ], null, [1], [], MaxChars).Result;
        var convertedSection = Assert.Single(converted.Sections);
        Assert.Equal(DocumentSectionKind.Body, convertedSection.Kind);
        Assert.Null(convertedSection.Html);
    }

    [Fact]
    public void 人工补录行认领组后应覆盖该组且不得再重放基线()
    {
        // 前端「转为可编辑文本行」产生的展开行没有基线行号，只带 originGroupKey；
        // 重建必须按组认领并抑制防御性基线兜底，否则该组文本会被重复输出。
        var (pages, props, groups) = CreateTableBaseline();
        AiKnowledgeOcrProofreadItem Expanded(string text, double top)
            => new("line", "g0", [], text, 10, top, 210, top + 18, null, "manual", true, false, null, false);

        var result = ProofreadTextAssembler.Build(pages, props, groups,
        [
            new AiKnowledgeOcrProofreadPagePayload(1, false,
                [Expanded("表头", 60), Expanded("数据", 80)])
        ], null, [1], [], MaxChars).Result;

        var section = Assert.Single(result.Sections);
        Assert.Equal("表头\n数据", section.Text);
        Assert.DoesNotContain(result.Sections, item => item.Text.Contains("表格文本"));
    }

    [Fact]
    public void 空正文占位片段应原样保留()
    {
        var (pages, props, groups) = CreateBaseline();
        props.Add(new AiKnowledgeOcrSectionProps(string.Empty, null, null, 1, null, 140, 40, null,
            "Figure", "image", null, false));
        groups.Add(new AiKnowledgeOcrBaselineGroup(3, 1, "ocr", "Figure", false, true, null, []));

        var result = ProofreadTextAssembler.Build(pages, props, groups, [], null, [1], [], MaxChars).Result;

        var placeholder = result.Sections.Single(section => section.RegionLabel == "image");
        Assert.Equal(string.Empty, placeholder.Text);
        Assert.Equal(string.Join("\n", result.Sections.Select(section => section.Text)), result.Text);
    }

    [Fact]
    public void 不可读页补录后应移出未读出页并插入到该页位置()
    {
        var (pages, props, groups) = CreateBaseline();
        var payload = new[]
        {
            new AiKnowledgeOcrProofreadPagePayload(2, false,
            [
                ManualLineItem("补录的第一行", 100),
                ManualLineItem("补录的第二行", 130)
            ])
        };

        var result = ProofreadTextAssembler.Build(pages, props, groups, payload, null, [1], [2], MaxChars).Result;

        Assert.DoesNotContain(2, result.UnreadablePages);
        Assert.Null(result.Note);
        var sections = result.Sections.ToList();
        var 补录 = sections.Single(section => section.Page == 2);
        Assert.Equal("补录的第一行\n补录的第二行", 补录.Text);
        Assert.True(sections.FindLastIndex(section => section.Page == 1)
            < sections.FindIndex(section => section.Page == 2));
    }

    [Fact]
    public void 标题组改文本应同步标题且正文组标题保留()
    {
        var (pages, props, groups) = CreateBaseline();
        props[1] = props[1] with { Heading = "第一条标题" };
        var payload = new[]
        {
            new AiKnowledgeOcrProofreadPagePayload(1, false,
            [
                LineItem(0, ["g0l0"], "第一章 修订标题", 20, 0.95),
                LineItem(1, ["g1l0"], "第一条 正文改写。", 60, 0.9)
            ])
        };

        var result = ProofreadTextAssembler.Build(pages, props, groups, payload, null, [1], [], MaxChars).Result;

        Assert.Equal("第一章 修订标题", result.Sections[0].Heading);
        Assert.Equal(1, result.Sections[0].HeadingLevel);
        Assert.Equal("第一条标题", result.Sections[1].Heading);
    }

    [Fact]
    public void 媒体引用应在文本变长或锚点被删后仍落在合法区间()
    {
        var (pages, props, groups) = CreateBaseline();
        const string anchor = "图形说明";
        var baselineStart = "第一章 总则\n第一条".Length;
        var reference = new DocumentMediaRef(501, 1, baselineStart, baselineStart + anchor.Length, anchor, 9001);
        props[1] = props[1] with { Text = "第一条图形说明" };
        groups[1] = groups[1] with { Lines = [Line(1, 0, "第一条图形说明", 60)] };

        var grown = ProofreadTextAssembler.Build(pages, props, groups,
        [
            new AiKnowledgeOcrProofreadPagePayload(1, false,
                [LineItem(1, ["g1l0"], "第一条图形说明补充", 60, 0.9)])
        ], [reference], [1], [], MaxChars);
        var grownRef = Assert.Single(grown.MediaRefs);
        Assert.True(grownRef.EndPosition > grownRef.StartPosition);
        Assert.InRange(grownRef.StartPosition, 0, grown.Result.Text.Length);
        Assert.Contains(anchor, grown.Result.Text.Substring(grownRef.StartPosition,
            grownRef.EndPosition - grownRef.StartPosition));

        var removed = ProofreadTextAssembler.Build(pages, props, groups,
        [
            new AiKnowledgeOcrProofreadPagePayload(1, false,
                [LineItem(1, ["g1l0"], "第一条后文", 60, 0.9)])
        ], [reference], [1], [], MaxChars);
        var fallbackRef = Assert.Single(removed.MediaRefs);
        Assert.True(fallbackRef.EndPosition > fallbackRef.StartPosition);
        var chunks = AiKnowledgeMediaRefBinder.Apply(removed.MediaRefs,
            new KnowledgeChunker(Options.Create(new AiRagOptions())).ChunkDocument(removed.Result.Sections,
                removed.Result.Text));
        Assert.Contains(chunks, chunk => chunk.MediaRefsJson is not null);
    }

    [Fact]
    public void 超过字符上限应拒绝重建()
    {
        var (pages, props, groups) = CreateBaseline();

        Assert.Throws<DomainException>(() => ProofreadTextAssembler.Build(pages, props, groups, [], null, [1],
            [], 10));
    }

    private static (List<AiKnowledgeOcrPageGeometry> Pages, List<AiKnowledgeOcrSectionProps> Props,
        List<AiKnowledgeOcrBaselineGroup> Groups) CreateBaseline()
    {
        var pages = new List<AiKnowledgeOcrPageGeometry> { new(1, 595, 842), new(2, 595, 842) };
        var props = new List<AiKnowledgeOcrSectionProps>
        {
            new("第一章 总则", "第一章 总则", 1, 1, null, 20, 40, 0.95, "Title", null, null, false),
            new("第一条 制定本法。", null, null, 1, null, 60, 40, 0.9, "Body", null, null, false),
            new("第二条 解释如下。", null, null, 1, null, 90, 40, 0.4, "Body", null, null, false)
        };
        var groups = new List<AiKnowledgeOcrBaselineGroup>
        {
            new(0, 1, "ocr", "Title", false, false, 20, [Line(0, 0, "第一章 总则", 20)]),
            new(1, 1, "ocr", "Body", false, false, 60, [Line(1, 0, "第一条 制定本法。", 60)]),
            new(2, 1, "ocr", "Body", false, false, 90, [Line(2, 0, "第二条 解释如下。", 90, 0.4)])
        };
        return (pages, props, groups);
    }

    private static (List<AiKnowledgeOcrPageGeometry> Pages, List<AiKnowledgeOcrSectionProps> Props,
        List<AiKnowledgeOcrBaselineGroup> Groups) CreateThreeGroupBaseline()
    {
        var pages = new List<AiKnowledgeOcrPageGeometry> { new(1, 595, 842) };
        var props = new List<AiKnowledgeOcrSectionProps>
        {
            new("A1\nA2", null, null, 1, null, 20, 40, 0.9, "Body", null, null, false),
            new("B1\nB2", null, null, 1, null, 70, 40, 0.9, "Body", null, null, false)
        };
        var groups = new List<AiKnowledgeOcrBaselineGroup>
        {
            new(0, 1, "ocr", "Body", false, false, 20, [Line(0, 0, "A1", 20), Line(0, 1, "A2", 40)]),
            new(1, 1, "ocr", "Body", false, false, 70, [Line(1, 0, "B1", 70), Line(1, 1, "B2", 90)])
        };
        return (pages, props, groups);
    }

    private static (List<AiKnowledgeOcrPageGeometry> Pages, List<AiKnowledgeOcrSectionProps> Props,
        List<AiKnowledgeOcrBaselineGroup> Groups) CreateTableBaseline()
    {
        var pages = new List<AiKnowledgeOcrPageGeometry> { new(1, 595, 842) };
        var props = new List<AiKnowledgeOcrSectionProps>
        {
            new("表格文本", null, null, 1, "<table><tr><td>表头</td></tr></table>", 60, 40, 0.8, "Table",
                "table", null, true)
        };
        var groups = new List<AiKnowledgeOcrBaselineGroup>
        {
            new(0, 1, "ocr", "Table", true, true, 60,
                [new AiKnowledgeOcrBaselineLine("g0l0", "表头", 10, 60, 210, 78, 0.8),
                    new AiKnowledgeOcrBaselineLine("g0l1", "数据", 10, 80, 210, 98, 0.8)])
        };
        return (pages, props, groups);
    }

    private static AiKnowledgeOcrProofreadItem LineItem(int groupIndex, string[] originLineIds, string text,
        double top, double? score, bool modified = true)
        => new("line", $"g{groupIndex}", originLineIds, text, 10, top, 210, top + 18, score,
            "manual", modified, false, null, false);

    private static AiKnowledgeOcrProofreadItem ManualLineItem(string text, double top)
        => new("line", null, [], text, 10, top, 210, top + 18, null, "manual", true, false, null, false);

    private static AiKnowledgeOcrProofreadItem LockedItem(int groupIndex)
        => new("lockedSection", $"g{groupIndex}", [], string.Empty, null, null, null, null, null,
            "baseline", false, false, "Table", true);

    private static AiKnowledgeOcrBaselineLine Line(int groupIndex, int sequence, string text, double top,
        double? score = 0.9)
        => new($"g{groupIndex}l{sequence}", text, 10, top, 210, top + 18, score);
}
