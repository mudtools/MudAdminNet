using System.Text.Json;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiKnowledge.Tests.OcrProofread;

/// <summary>
/// 校对基线快照构建：行 ID 稳定性、锁定判定、媒体引用固化与异常拒绝。
/// </summary>
public sealed class AiKnowledgeOcrBaselineBuilderTests
{
    [Fact]
    public void 同一次抽取重复构建应得到相同哈希与稳定行号()
    {
        var extracted = CreateExtracted();

        var first = AiKnowledgeOcrBaselineBuilder.Build(extracted, null);
        var second = AiKnowledgeOcrBaselineBuilder.Build(extracted, null);

        Assert.Equal(first.BaselineHash, second.BaselineHash);
        Assert.Equal(2, first.LineCount);
        var groups = DeserializeGroups(first);
        Assert.Equal(["g0l0"], groups[0].Lines.Select(line => line.LineId));
        Assert.All(groups, group => Assert.Equal(group.GroupIndex, groups.IndexOf(group)));
    }

    [Fact]
    public void 空占位与表格片段应锁定且来源类型按置信度判定()
    {
        var result = AiKnowledgeOcrBaselineBuilder.Build(CreateExtracted(), null);

        var groups = DeserializeGroups(result);
        Assert.False(groups[0].Locked);
        Assert.True(groups[1].Locked);
        Assert.Equal("Figure", groups[1].SectionKind);
        Assert.True(groups[2].Locked);
        Assert.True(groups[2].HasTableHtml);
        Assert.Equal("ocr", groups[0].SourceKind);
    }

    [Fact]
    public void 缺少行级快照时应拒绝生成基线()
    {
        var extracted = new DocumentTextResult("文本", false, null)
        {
            Sections = [new DocumentSection("文本")],
            LineSnapshot = null
        };

        Assert.Throws<DomainException>(() => AiKnowledgeOcrBaselineBuilder.Build(extracted, null));
    }

    [Fact]
    public void 行组下标与片段顺序不一致时应拒绝生成基线()
    {
        var extracted = new DocumentTextResult("文本", false, null)
        {
            Sections = [new DocumentSection("文本")],
            LineSnapshot = new DocumentLineSnapshot(1,
                [new DocumentPageGeometry(1, 595, 842)],
                [new DocumentSectionLineGroup(1, 1, [new DocumentLineBox("文本", 10, 20, 210, 38, 0.9)])])
        };

        Assert.Throws<DomainException>(() => AiKnowledgeOcrBaselineBuilder.Build(extracted, null));
    }

    [Fact]
    public void 媒体引用非空时应固化到快照载荷()
    {
        var reference = new DocumentMediaRef(501, 1, 0, 4, "图形说明", 9001);

        var result = AiKnowledgeOcrBaselineBuilder.Build(CreateExtracted(), [reference]);

        Assert.NotNull(result.MediaRefsJson);
        var bound = JsonSerializer.Deserialize<List<DocumentMediaRef>>(result.MediaRefsJson!, JsonDefaults.Web)!;
        var mediaRef = Assert.Single(bound);
        Assert.Equal(501, mediaRef.SourceOssId);
    }

    private static List<AiKnowledgeOcrBaselineGroup> DeserializeGroups(
        AiKnowledgeOcrBaselineBuilder.BaselineBuildResult result)
        => JsonSerializer.Deserialize<List<AiKnowledgeOcrBaselineGroup>>(result.GroupsJson, JsonDefaults.Web)!;

    private static DocumentTextResult CreateExtracted()
    {
        var sections = new List<DocumentSection>
        {
            new("第一章 总则", Kind: DocumentSectionKind.Title, Page: 1),
            new(string.Empty, Kind: DocumentSectionKind.Figure, Page: 1, RegionLabel: "image"),
            new("表格文本", Kind: DocumentSectionKind.Table, Page: 1, Html: "<table></table>")
        };
        var groups = new List<DocumentSectionLineGroup>
        {
            new(0, 1, [new DocumentLineBox("第一章 总则", 10, 20, 210, 38, 0.9)]),
            new(1, 1, []),
            new(2, 1, [new DocumentLineBox("单元格", 10, 60, 210, 78, 0.8)])
        };
        return new DocumentTextResult("第一章 总则\n\n表格文本", false, null)
        {
            Sections = sections,
            OcrPages = [1],
            LineSnapshot = new DocumentLineSnapshot(1, [new DocumentPageGeometry(1, 595, 842)], groups)
        };
    }
}
