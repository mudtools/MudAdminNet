using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Tests.Chunking;

/// <summary>
/// 前置不变量：<c>DocumentTextResult.Text</c> 必须等于各 <c>DocumentSection.Text</c> 以 <c>"\n"</c> 拼接的结果
/// （<c>DocumentTextExtractor.BuildFromSections</c> 的既有实现）。
/// <para>
/// 分块侧的 <see cref="SectionRegions"/> 完全依赖这一口径把 section 映射回全文坐标；一旦抽取器改成别的分隔符，
/// 结构化元数据（Heading/Page）与块坐标会整体错位，因此在此锁定消费侧行为。
/// </para>
/// </summary>
public sealed class ExtractorSectionJoinTests
{
    [Fact]
    public void 按换行拼接全文时应得到顺序且不重叠的片段区间()
    {
        var sections = new List<DocumentSection>
        {
            new("第一章\n引言正文", Heading: "第一章", HeadingLevel: 1, Page: 1),
            new("1.1 背景\n背景正文", Heading: "1.1 背景", HeadingLevel: 2, Page: 1),
            new("第二章\n结论正文", Heading: "第二章", HeadingLevel: 1, Page: 2)
        };
        var fullText = string.Join("\n", sections.Select(section => section.Text));

        var regions = SectionRegions.Build(sections, fullText);

        Assert.Equal(sections.Count, regions.Count);
        Assert.Equal(0, regions[0].Start);
        Assert.Equal(fullText.Length, regions[^1].End);
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            Assert.Equal(sections[index].Text, fullText[region.Start..region.End]);
            Assert.Equal(sections[index].Heading, region.Heading);
            Assert.Equal(sections[index].HeadingLevel, region.HeadingLevel);
            Assert.Equal(sections[index].Page, region.Page);
            if (index > 0)
            {
                Assert.Equal(regions[index - 1].End + 1, region.Start);
            }
        }
    }

    [Fact]
    public void 重复段落应按出现顺序依次定位而不是全部命中首处()
    {
        var sections = new List<DocumentSection>
        {
            new("重复段落。", Heading: "A", HeadingLevel: 1),
            new("中间段落。", Heading: "B", HeadingLevel: 1),
            new("重复段落。", Heading: "C", HeadingLevel: 1)
        };
        var fullText = string.Join("\n", sections.Select(section => section.Text));

        var regions = SectionRegions.Build(sections, fullText);

        Assert.Equal(3, regions.Count);
        Assert.Equal(0, regions[0].Start);
        Assert.Equal(regions[0].End + 1, regions[1].Start);
        Assert.Equal(regions[1].End + 1, regions[2].Start);
        Assert.Equal(fullText.Length, regions[2].End);
    }

    [Fact]
    public void 片段文本不在全文中时应拒绝而不是猜测坐标()
    {
        var sections = new List<DocumentSection> { new("与全文不一致的片段") };
        var fullText = "另一段完全不同的文本";

        Assert.Throws<InvalidOperationException>(() => SectionRegions.Build(sections, fullText));
    }

    [Fact]
    public void 空片段应保留为零长区域且不影响后续定位()
    {
        var sections = new List<DocumentSection>
        {
            new("第一段。", Heading: "A", HeadingLevel: 1),
            new(string.Empty, Heading: "B", HeadingLevel: 1),
            new("第二段。", Heading: "C", HeadingLevel: 1)
        };
        var fullText = string.Join("\n", sections.Select(section => section.Text));

        var regions = SectionRegions.Build(sections, fullText);

        // BUG-01：空片段不再被丢弃——它承载图形/印章的版面标签与坐标，索引侧据此建语义占位块。
        Assert.Equal(3, regions.Count);
        Assert.Equal("B", regions[1].Heading);
        Assert.Equal(regions[0].End + 1, regions[1].Start);
        Assert.Equal(regions[1].Start, regions[1].End);
        Assert.Equal(regions[1].End + 1, regions[2].Start);
        Assert.Equal("A", regions[0].Heading);
        Assert.Equal("C", regions[2].Heading);
    }

    [Fact]
    public void 拼接全文下的层级分块应满足坐标契约()
    {
        var sections = new List<DocumentSection>
        {
            new("第一章\n" + new string('甲', 260), Heading: "第一章", HeadingLevel: 1, Page: 1),
            new("1.1 背景\n" + new string('乙', 260), Heading: "1.1 背景", HeadingLevel: 2, Page: 1)
        };
        var fullText = string.Join("\n", sections.Select(section => section.Text));
        var options = new ChunkingOptions { TargetChars = 120, OverlapChars = 20 };

        var chunks = new HierarchicalMergerChunkingStrategy().ChunkSections(sections, fullText, options);

        Assert.NotEmpty(chunks);
        for (var index = 0; index < chunks.Count; index++)
        {
            var chunk = chunks[index];
            var body = fullText[chunk.StartPosition..chunk.EndPosition];
            Assert.Equal(chunk.PrefixText + body, chunk.Text);
            if (index > 0)
            {
                Assert.True(chunk.StartPosition >= chunks[index - 1].StartPosition);
            }
        }
    }

    [Fact]
    public void 全文与片段不同源时层级分块应显式失败()
    {
        var sections = new List<DocumentSection> { new("第一章\n正文") };
        var fullText = "全文与片段不同源";

        Assert.Throws<InvalidOperationException>(() =>
            new HierarchicalMergerChunkingStrategy().ChunkSections(sections, fullText,
                new ChunkingOptions { TargetChars = 100, OverlapChars = 0 }));
    }

    [Fact]
    public void 空白全文应由层级分块拒绝()
    {
        Assert.Throws<DomainException>(() =>
            new HierarchicalMergerChunkingStrategy().ChunkSections([], string.Empty,
                new ChunkingOptions { TargetChars = 100, OverlapChars = 0 }));
    }
}
