using System.Numerics;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;

using Sdcb.SimdPaddleOCR;

namespace MudAdmin.Documents.Extraction.Tables;

/// <summary>
/// 表格官方合并（docs/需求说明-06-AI知识库.md §4.5）：本工程<b>唯一</b>引用 Sdcb 表格类型的适配器。
/// 把中性结构快照 <see cref="DocumentTableStructure"/> 重建为 <see cref="PaddleOcrTableStructure"/>，
/// 调 <see cref="PaddleOcrTableRecognition.Merge"/> 得到 HTML，再由 <see cref="TableHtmlText"/> 渲染 Text。
/// <para>
/// 坐标口径：官方 Merge 的 <c>tableX/tableY</c> 是裁剪起点在<b>页面位图</b>中的像素坐标，
/// <c>imageWidth/imageHeight</c> 是该页面位图宽高；OCR 行坐标由页面 pt 按页面几何归一到该位图后传入。
/// </para>
/// </summary>
internal static class TableOfficialRenderer
{
    public static bool TryRender(DocumentLayoutTable table, IReadOnlyList<TextSpan> spans,
        double pageWidthPt, double pageHeightPt, int pixelWidth, int pixelHeight,
        out string html, out string text)
    {
        html = string.Empty;
        text = string.Empty;
        var snapshot = table.Structure;
        if (snapshot is null || table.RowCount <= 1 || table.ColumnCount <= 1)
        {
            return false;
        }
        if (pageWidthPt <= 0 || pageHeightPt <= 0 || pixelWidth <= 0 || pixelHeight <= 0)
        {
            return false;
        }

        try
        {
            var structure = RebuildStructure(snapshot);
            var lines = ToTableTexts(spans, pageWidthPt, pageHeightPt, pixelWidth, pixelHeight);
            var merged = PaddleOcrTableRecognition.Merge(structure, lines,
                snapshot.CropX, snapshot.CropY, pixelWidth, pixelHeight);
            if (string.IsNullOrWhiteSpace(merged))
            {
                return false;
            }
            var rendered = TableHtmlText.Render(merged);
            if (rendered.Length == 0)
            {
                return false;
            }
            html = merged;
            text = rendered;
            return true;
        }
        catch (Exception)
        {
            // 官方合并失败按“结构不可用”降级（调用方记录原因并回退区域文本），不中断整页抽取
            return false;
        }
    }

    /// <summary>中性快照 → 组件结构：token 原样、单元格框取整并带四角（Merge 按角点包围盒匹配）。</summary>
    private static PaddleOcrTableStructure RebuildStructure(DocumentTableStructure snapshot)
    {
        var cells = new PaddleOcrTableCell[snapshot.Cells.Count];
        for (var index = 0; index < snapshot.Cells.Count; index++)
        {
            var box = snapshot.Cells[index];
            var x1 = Math.Clamp((int)Math.Round(box.Left), 0, snapshot.ImageWidth);
            var y1 = Math.Clamp((int)Math.Round(box.Top), 0, snapshot.ImageHeight);
            var x2 = Math.Clamp((int)Math.Round(box.Right), 0, snapshot.ImageWidth);
            var y2 = Math.Clamp((int)Math.Round(box.Bottom), 0, snapshot.ImageHeight);
            if (x2 <= x1)
            {
                x2 = Math.Min(x1 + 1, snapshot.ImageWidth);
            }
            if (y2 <= y1)
            {
                y2 = Math.Min(y1 + 1, snapshot.ImageHeight);
            }
            cells[index] = new PaddleOcrTableCell
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Corners =
                [
                    new Vector2(x1, y1),
                    new Vector2(x2, y1),
                    new Vector2(x2, y2),
                    new Vector2(x1, y2)
                ]
            };
        }

        return new PaddleOcrTableStructure
        {
            Tokens = [.. snapshot.Tokens],
            Cells = cells,
            Score = 0f,
            ImageWidth = snapshot.ImageWidth,
            ImageHeight = snapshot.ImageHeight
        };
    }

    /// <summary>OCR/文字片段（页面 pt）→ 官方表格文本行（页面位图像素，左上原点）。</summary>
    private static List<PaddleOcrTableText> ToTableTexts(IReadOnlyList<TextSpan> spans,
        double pageWidthPt, double pageHeightPt, int pixelWidth, int pixelHeight)
    {
        var scaleX = pixelWidth / pageWidthPt;
        var scaleY = pixelHeight / pageHeightPt;
        var lines = new List<PaddleOcrTableText>(spans.Count);
        foreach (var span in spans)
        {
            var value = span.Text.Trim();
            if (value.Length == 0)
            {
                continue;
            }
            var x1 = Clamp(span.Left * scaleX, 0, pixelWidth);
            var y1 = Clamp(span.Top * scaleY, 0, pixelHeight);
            var x2 = Clamp(span.Right * scaleX, 0, pixelWidth);
            var y2 = Clamp(span.Bottom * scaleY, 0, pixelHeight);
            if (x2 <= x1)
            {
                x2 = Math.Min(x1 + 1, pixelWidth);
            }
            if (y2 <= y1)
            {
                y2 = Math.Min(y1 + 1, pixelHeight);
            }
            lines.Add(new PaddleOcrTableText(x1, y1, x2, y2, value));
        }
        return lines;
    }

    private static float Clamp(double value, double min, double max)
        => (float)Math.Clamp(value, min, max);
}
