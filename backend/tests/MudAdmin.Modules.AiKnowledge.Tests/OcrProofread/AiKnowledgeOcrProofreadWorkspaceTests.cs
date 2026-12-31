using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.OcrProofread;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Tests.OcrProofread;

/// <summary>
/// 校对工作区组装：锁定块只读明细投影、草稿页优先与缺省页选择。
/// </summary>
public sealed class AiKnowledgeOcrProofreadWorkspaceTests
{
    [Fact]
    public void 基线页锁定表格块应携带只读行明细()
    {
        var baseline = AiKnowledgeOcrBaselineBuilder.Build(CreateExtracted(), null);
        var document = CreateDocument();

        var workspace = AiKnowledgeOcrProofreadWorkspace.Build(
            document,
            ProofreadJson.DecodePages(baseline.PagesJson),
            ProofreadJson.DecodeGroups(baseline.GroupsJson),
            ProofreadJson.DecodeSectionProps(baseline.SectionPropsJson),
            [],
            false,
            [],
            false,
            1,
            0.85,
            requestedPage: 2);

        Assert.Equal(2, workspace.CurrentPage);
        Assert.Equal(595, workspace.PageWidth);
        Assert.Equal(2, workspace.Items.Count);
        var locked = workspace.Items[0];
        Assert.Equal(AiKnowledgeOcrProofreadShape.LockedSectionItemType, locked.ItemType);
        Assert.True(locked.ConvertibleTable);
        Assert.Equal("Table", locked.LockedKind);
        Assert.Empty(locked.Text);
        var line = Assert.Single(locked.TableLines);
        Assert.Equal("单元格", line.Text);
        Assert.Equal(0.8, line.Score);
    }

    [Fact]
    public void 非表格锁定块不应附带表格行明细()
    {
        var baseline = AiKnowledgeOcrBaselineBuilder.Build(CreateExtracted(), null);
        var document = CreateDocument();

        var workspace = AiKnowledgeOcrProofreadWorkspace.Build(
            document,
            ProofreadJson.DecodePages(baseline.PagesJson),
            ProofreadJson.DecodeGroups(baseline.GroupsJson),
            ProofreadJson.DecodeSectionProps(baseline.SectionPropsJson),
            [],
            false,
            [],
            false,
            1,
            0.85,
            requestedPage: 1);

        Assert.Equal(2, workspace.Items.Count);
        var figure = workspace.Items[1];
        Assert.Equal("Figure", figure.LockedKind);
        Assert.False(figure.ConvertibleTable);
        Assert.Empty(figure.TableLines);
        Assert.Empty(workspace.Items[0].TableLines);
    }

    [Fact]
    public void 存在草稿页时应优先投影草稿项()
    {
        var baseline = AiKnowledgeOcrBaselineBuilder.Build(CreateExtracted(), null);
        var document = CreateDocument();
        var draft = new AiKnowledgeOcrProofreadPagePayload(2, false,
        [
            new AiKnowledgeOcrProofreadItem(
                AiKnowledgeOcrProofreadShape.LineItemType,
                "g2",
                ["g2l0"],
                "人工修正",
                10, 60, 210, 78,
                0.8,
                AiKnowledgeOcrProofreadShape.OriginManual,
                true,
                false,
                null,
                false)
        ]);

        var workspace = AiKnowledgeOcrProofreadWorkspace.Build(
            document,
            ProofreadJson.DecodePages(baseline.PagesJson),
            ProofreadJson.DecodeGroups(baseline.GroupsJson),
            ProofreadJson.DecodeSectionProps(baseline.SectionPropsJson),
            [draft],
            true,
            [],
            false,
            3,
            0.85,
            requestedPage: 2);

        Assert.Equal([2], workspace.ModifiedPages);
        var item = Assert.Single(workspace.Items);
        Assert.Equal(AiKnowledgeOcrProofreadShape.OriginManual, item.Origin);
        Assert.True(item.Modified);
        Assert.Empty(item.TableLines);
    }

    [Fact]
    public void 未指定页码时应落在首个低置信页()
    {
        var baseline = AiKnowledgeOcrBaselineBuilder.Build(CreateExtracted(), null);
        var document = CreateDocument();

        var workspace = AiKnowledgeOcrProofreadWorkspace.Build(
            document,
            ProofreadJson.DecodePages(baseline.PagesJson),
            ProofreadJson.DecodeGroups(baseline.GroupsJson),
            ProofreadJson.DecodeSectionProps(baseline.SectionPropsJson),
            [],
            false,
            [],
            false,
            1,
            0.85,
            requestedPage: null);

        Assert.Equal(2, workspace.CurrentPage);
        Assert.Contains(2, workspace.LowConfidencePages);
    }

    private static AiKnowledgeDocument CreateDocument()
    {
        var document = AiKnowledgeDocument.Create(1, 2, "ocr.pdf", "application/pdf", 10, 1, "T1");
        document.OcrPages = "1,2";
        document.UnreadablePages = null;
        document.LowConfidencePages = "2";
        document.OcrAverageConfidence = 0.82;
        return document;
    }

    private static DocumentTextResult CreateExtracted()
    {
        var sections = new List<DocumentSection>
        {
            new("第一章 总则", Kind: DocumentSectionKind.Title, Page: 1),
            new(string.Empty, Kind: DocumentSectionKind.Figure, Page: 1, RegionLabel: "image"),
            new("表格文本", Kind: DocumentSectionKind.Table, Page: 2, Html: "<table></table>"),
            new("正文行", Kind: DocumentSectionKind.Body, Page: 2)
        };
        var groups = new List<DocumentSectionLineGroup>
        {
            new(0, 1, [new DocumentLineBox("第一章 总则", 10, 20, 210, 38, 0.9)]),
            new(1, 1, []),
            new(2, 2, [new DocumentLineBox("单元格", 10, 60, 210, 78, 0.8)]),
            new(3, 2, [new DocumentLineBox("正文行", 10, 90, 210, 108, 0.95)])
        };
        return new DocumentTextResult("第一章 总则\n\n表格文本", false, null)
        {
            Sections = sections,
            OcrPages = [1, 2],
            LineSnapshot = new DocumentLineSnapshot(2,
                [new DocumentPageGeometry(1, 595, 842), new DocumentPageGeometry(2, 595, 842)], groups)
        };
    }
}
