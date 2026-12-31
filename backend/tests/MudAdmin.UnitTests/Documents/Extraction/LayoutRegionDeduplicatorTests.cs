using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>页内区域去重：同页重叠的相同/包含文本收敛，跨栏、跨页与无框文本保留。</summary>
public sealed class LayoutRegionDeduplicatorTests
{
    [Fact]
    public void 同页重叠的相同文本应只保留信息更完整的一份()
    {
        var sections = new List<DocumentSection>
        {
            Section("重复条款文本", 1, 0.9),
            Section("重复条款文本", 1, 0.5)
        };
        var groups = new List<IReadOnlyList<DocumentLineBox>>
        {
            Lines(10, 10, 200, 30, 0.9),
            Lines(12, 11, 202, 31, 0.5)
        };

        var result = LayoutRegionDeduplicator.Dedupe(sections, groups);

        var kept = Assert.Single(result.Sections);
        Assert.Equal(0.9, kept.Confidence!.Value);
        var keptGroup = Assert.Single(result.Groups);
        Assert.Same(groups[0], keptGroup);
        Assert.Equal(1, result.RemovedSpanCount);
        Assert.Equal("重复条款文本".Length, result.RemovedCharCount);
        Assert.Equal("region_identical", Assert.Single(result.AuditItems).Reason);
    }

    [Fact]
    public void 同页包含关系的小框应被大段吸收()
    {
        var sections = new List<DocumentSection>
        {
            Section("完整的法律条款正文", 1, 0.9),
            Section("条款", 1, 0.8)
        };
        var groups = new List<IReadOnlyList<DocumentLineBox>>
        {
            Lines(10, 10, 300, 40, 0.9),
            Lines(20, 15, 80, 25, 0.8)
        };

        var result = LayoutRegionDeduplicator.Dedupe(sections, groups);

        Assert.Equal("完整的法律条款正文", Assert.Single(result.Sections).Text);
        Assert.Equal("region_substring_overlap", Assert.Single(result.AuditItems).Reason);
    }

    [Fact]
    public void 不同栏且不重叠的相同文本必须保留()
    {
        var sections = new List<DocumentSection>
        {
            Section("相同栏目说明文字", 1, 0.9),
            Section("相同栏目说明文字", 1, 0.9)
        };
        var groups = new List<IReadOnlyList<DocumentLineBox>>
        {
            Lines(10, 10, 100, 30, 0.9),
            Lines(300, 10, 400, 30, 0.9)
        };

        var result = LayoutRegionDeduplicator.Dedupe(sections, groups);

        Assert.Equal(2, result.Sections.Count);
        Assert.Equal(0, result.RemovedSpanCount);
    }

    [Fact]
    public void 跨页相同坐标不得去重且无行框时保持保守()
    {
        var sections = new List<DocumentSection>
        {
            Section("跨页页脚样例文字", 1, 0.9),
            Section("跨页页脚样例文字", 2, 0.9)
        };
        var groups = new List<IReadOnlyList<DocumentLineBox>>
        {
            Lines(10, 770, 200, 790, 0.9),
            Lines(10, 770, 200, 790, 0.9)
        };

        var withGeometry = LayoutRegionDeduplicator.Dedupe(sections, groups);
        Assert.Equal(2, withGeometry.Sections.Count);

        var withoutGeometry = LayoutRegionDeduplicator.Dedupe(sections, null);
        Assert.Equal(2, withoutGeometry.Sections.Count);
        Assert.All(withoutGeometry.Groups, group => Assert.Empty(group));
    }

    [Fact]
    public void 跨栏且几何重叠的相同文本必须保留()
    {
        var sections = new List<DocumentSection>
        {
            Section("结论：有效", 1, 0.9, columnIndex: 1),
            Section("结论：有效", 1, 0.9, columnIndex: 2)
        };
        var groups = new List<IReadOnlyList<DocumentLineBox>>
        {
            Lines(100, 10, 220, 30, 0.9),
            Lines(150, 12, 270, 32, 0.9)
        };

        var result = LayoutRegionDeduplicator.Dedupe(sections, groups);

        Assert.Equal(2, result.Sections.Count);
        Assert.Equal(0, result.RemovedSpanCount);
    }

    [Fact]
    public void 同栏重叠的相同文本仍应去重()
    {
        var sections = new List<DocumentSection>
        {
            Section("结论：有效", 1, 0.9, columnIndex: 1),
            Section("结论：有效", 1, 0.8, columnIndex: 1)
        };
        var groups = new List<IReadOnlyList<DocumentLineBox>>
        {
            Lines(100, 10, 220, 30, 0.9),
            Lines(102, 11, 222, 31, 0.8)
        };

        var result = LayoutRegionDeduplicator.Dedupe(sections, groups);

        var kept = Assert.Single(result.Sections);
        Assert.Equal(0.9, kept.Confidence!.Value);
    }

    private static DocumentSection Section(string text, int page, double? confidence,
        int columnIndex = 0)
        => new(text, Page: page, Confidence: confidence, ColumnIndex: columnIndex);

    private static IReadOnlyList<DocumentLineBox> Lines(double left, double top, double right,
        double bottom, double score)
        => [new DocumentLineBox("文本行", left, top, right, bottom, score)];
}
