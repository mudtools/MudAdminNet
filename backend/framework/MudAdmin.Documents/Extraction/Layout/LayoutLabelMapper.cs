using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Layout;

/// <summary>
/// 版面标签映射纯函数：模型原始标签 → 契约区域语义、标题层级推断、图表注改判。
/// 唯一映射入口：新增模型标签时只在此处补映射，避免映射散落到推理与装配两侧。
/// </summary>
internal static class LayoutLabelMapper
{
    /// <summary>PP-DocLayoutV4（与 V3 共用的 25 类）→ 契约区域语义。</summary>
    internal static DocumentRegionKind MapLabel(string label) => label switch
    {
        "doc_title" or "paragraph_title" => DocumentRegionKind.Title,
        "table" => DocumentRegionKind.Table,
        "image" or "chart" or "header_image" or "footer_image" => DocumentRegionKind.Figure,
        "figure_title" => DocumentRegionKind.FigureCaption,
        "display_formula" or "inline_formula" or "formula_number" => DocumentRegionKind.Formula,
        "vertical_text" => DocumentRegionKind.VerticalText,
        "seal" => DocumentRegionKind.Seal,
        "footnote" or "vision_footnote" => DocumentRegionKind.Footnote,
        "reference" or "reference_content" => DocumentRegionKind.Reference,
        "number" => DocumentRegionKind.PageNumber,
        "header" or "footer" => DocumentRegionKind.HeaderFooter,
        _ => DocumentRegionKind.Body,
    };

    /// <summary>标题层级：<c>doc_title</c> 为 1，<c>paragraph_title</c> 缺省 2（由抽取器按文案再推断）。</summary>
    internal static int TitleLevel(string rawLabel) => rawLabel == "doc_title" ? 1 : 2;

    /// <summary>
    /// 版面模型用同一个 <c>figure_title</c> 表示图注与表注：按中心距离把更靠近表格的标题改判为表注，
    /// 供表格 HTML 输出 <c>&lt;caption&gt;</c>。表注/图注语义一致，只有吸附目标不同。
    /// </summary>
    internal static void RelabelFigureTitles(List<DocumentLayoutRegion> regions)
    {
        var tables = regions.Where(region => region.Kind == DocumentRegionKind.Table).ToList();
        if (tables.Count == 0)
        {
            return;
        }
        var figures = regions.Where(region => region.Kind == DocumentRegionKind.Figure).ToList();
        for (var index = 0; index < regions.Count; index++)
        {
            var caption = regions[index];
            if (caption.Kind != DocumentRegionKind.FigureCaption)
            {
                continue;
            }
            var tableDistance = tables.Min(table => CenterDistance(caption, table));
            var figureDistance = figures.Count == 0
                ? double.MaxValue
                : figures.Min(figure => CenterDistance(caption, figure));
            if (tableDistance < figureDistance)
            {
                regions[index] = caption with { Kind = DocumentRegionKind.TableCaption };
            }
        }
    }

    private static double CenterDistance(DocumentLayoutRegion first, DocumentLayoutRegion second)
    {
        var dx = first.Left + (first.Right - first.Left) / 2 - (second.Left + (second.Right - second.Left) / 2);
        var dy = first.Top + (first.Bottom - first.Top) / 2 - (second.Top + (second.Bottom - second.Top) / 2);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
