using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Tables;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 区域 / 片段装配纯函数：按区域成段、表格与印章定位、图注吸附、阅读序输出、坐标逆映射；无状态。
/// <para>装配四段（表格 → 印章 → 图注 → 主脊）已委托给独立协作者，本类型保留纯函数与共享判据。</para>
/// </summary>
internal static class PdfRegionAssembler
{
    /// <summary>图注配对时允许“图片底边”高出“图注顶边”的垂直容差（pt）：图注通常在图下方一行内。</summary>
    private const double CaptionTolerance = 24;

    /// <summary>
    /// 区域级装配：有版面时按区域成段并带 <see cref="DocumentSection.Kind"/>；无版面时退化为整页单段，避免“模型缺失=内容消失”。
    /// </summary>
    internal static List<DocumentSection> Assemble(RegionAssemblyContext ctx)
        => [.. AssembleDetailed(ctx).Sections];

    /// <summary>
    /// 区域级装配（含片段池）：有版面时按区域成段并带 <see cref="DocumentSection.Kind"/>；无版面时退化为整页单段。
    /// </summary>
    internal static RegionAssemblyResult AssembleDetailed(RegionAssemblyContext ctx)
    {
        if (ctx.Layout is null || ctx.Layout.Regions.Count == 0)
        {
            var fallback = AssembleWithoutLayout(ctx);
            return new RegionAssemblyResult(fallback,
                fallback.Count == 0 ? [] : [ctx.Spans]);
        }

        var draft = new RegionAssemblyDraft(ctx.Layout.Regions.Count);
        TableSectionAssembler.Build(ctx, draft);

        // 表格区域内文字不进正文（已被结构化片段吸收）
        draft.BodySpans = ctx.Spans
            .Where(span => !draft.TableBounds.Any(table => InBox(span.CenterX, span.CenterY,
                table.Left, table.Top, table.Right, table.Bottom)))
            .ToList();

        SealSectionAssembler.Build(ctx, draft);
        FigureCaptionBinder.Bind(ctx, draft);
        SectionOrderEmitter.Emit(ctx, draft);
        SectionOrderEmitter.ReportSkippedRegions(ctx, draft);
        return new RegionAssemblyResult(draft.Sections, draft.SectionSpanGroups);
    }

    /// <summary>无结构整页：文本单段，坐标取首个片段（若有）。</summary>
    private static List<DocumentSection> AssembleWithoutLayout(RegionAssemblyContext ctx)
    {
        if (ctx.PageText.Length == 0)
        {
            return [];
        }
        var first = ctx.Spans.Count == 0
            ? null
            : ctx.Spans.OrderBy(span => span.Top).ThenBy(span => span.Left).First();
        (double? Top, double? Left)? point = first is null ? null : ToOutput(first, ctx.Normalized);
        return [WithConfidence(
            new DocumentSection(ctx.PageText, Page: ctx.PageNumber, Top: point?.Top, Left: point?.Left),
            ctx.Spans)];
    }

    /// <summary>区域语义描述查询（调用方预生成，避免每段重复推断）。</summary>
    internal static string? DescriptionOf(RegionAssemblyContext ctx, DocumentLayoutRegion? region)
        => region is not null && ctx.RegionDescriptions is not null && ctx.RegionDescriptions.TryGetValue(region, out var text)
            ? text
            : null;

    /// <summary>区域图片载荷查询（图形裁剪图，供多模态引用生成缩略图）。</summary>
    internal static DocumentSectionMedia? MediaOf(RegionAssemblyContext ctx, DocumentLayoutRegion? region)
        => region is not null && ctx.RegionMedia is not null && ctx.RegionMedia.TryGetValue(region, out var media)
            ? media
            : null;

    /// <summary>区域内的文字片段（按片段中心点落在区域内）</summary>
    internal static List<TextSpan> SpansInRegion(IReadOnlyList<TextSpan> spans, DocumentLayoutRegion region)
        => spans
            .Where(span => InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom))
            .ToList();

    /// <summary>合并两组文字片段</summary>
    internal static List<TextSpan> MergeSpans(List<TextSpan> first, List<TextSpan> second)
    {
        if (first.Count == 0)
        {
            return [.. second];
        }
        if (second.Count == 0)
        {
            return [.. first];
        }
        var merged = new List<TextSpan>(first.Count + second.Count);
        merged.AddRange(first);
        merged.AddRange(second);
        return merged;
    }

    /// <summary>
    /// 给片段写入按字符数加权的平均置信度：只统计带分数的 OCR 行，纯文字层片段（无分数）保持 <c>null</c>，绝不因低置信删行。
    /// </summary>
    internal static DocumentSection WithConfidence(DocumentSection section, IReadOnlyList<TextSpan>? spans)
    {
        if (spans is null || spans.Count == 0)
        {
            return section;
        }
        double sum = 0;
        var chars = 0;
        foreach (var span in spans)
        {
            if (span.Score is not { } score)
            {
                continue;
            }
            var weight = Math.Max(1, span.Text.Length);
            sum += score * weight;
            chars += weight;
        }
        return chars == 0 ? section : section with { Confidence = sum / chars };
    }

    /// <summary>区域 → 片段语义（显式 switch：新增区域类别时编译期提醒补映射）。</summary>
    internal static DocumentSectionKind ToSectionKind(DocumentRegionKind kind) => kind switch
    {
        DocumentRegionKind.Title => DocumentSectionKind.Title,
        DocumentRegionKind.Table => DocumentSectionKind.Table,
        DocumentRegionKind.Figure => DocumentSectionKind.Figure,
        DocumentRegionKind.FigureCaption => DocumentSectionKind.FigureCaption,
        DocumentRegionKind.TableCaption => DocumentSectionKind.TableCaption,
        DocumentRegionKind.Formula => DocumentSectionKind.Formula,
        DocumentRegionKind.VerticalText => DocumentSectionKind.VerticalText,
        DocumentRegionKind.Seal => DocumentSectionKind.Seal,
        DocumentRegionKind.Footnote => DocumentSectionKind.Footnote,
        DocumentRegionKind.Reference => DocumentSectionKind.Reference,
        _ => DocumentSectionKind.Body,
    };

    /// <summary>归一化坐标逆映射回原始显示坐标</summary>
    internal static (double? Top, double? Left) ToOutput(TextSpan span, DocumentNormalizedPage? normalized)
    {
        if (normalized is null || normalized.OrientationDegrees == 0)
        {
            return (span.Top, span.Left);
        }
        var point = normalized.ToSource(span.Left, span.Top);
        return (point.Y, point.X);
    }

    /// <summary>片段输出前统一坐标：区域左上角优先（比“首个片段”更稳定，印章/表格无文字时也有位置）。</summary>
    internal static DocumentSection WithOutputPoint(DocumentSection section, DocumentLayoutRegion region,
        DocumentNormalizedPage? normalized)
    {
        if (normalized is null || normalized.OrientationDegrees == 0)
        {
            return section with
            {
                Top = section.Top ?? region.Top,
                Left = section.Left ?? region.Left,
                // 栏归属随片段输出，供页内去重按“同页同栏”判定（跨栏相同文本一律保留）
                ColumnIndex = region.ColumnIndex,
            };
        }
        var bounds = normalized.ToSourceBounds(region.Left, region.Top, region.Right, region.Bottom);
        return section with
        {
            Top = bounds.Top,
            Left = bounds.Left,
            ColumnIndex = region.ColumnIndex,
        };
    }

    /// <summary>OCR 行框（归一化）→ 归一化空间的页面 pt 片段（排序/归属都在该空间内完成）。</summary>
    internal static List<TextSpan> MapOcrLines(IReadOnlyList<OcrTextLine>? lines, DocumentNormalizedPage normalized)
    {
        if (lines is null || lines.Count == 0)
        {
            return [];
        }
        var spans = new List<TextSpan>(lines.Count);
        foreach (var line in lines)
        {
            var span = TextSpan.FromOcrLine(line, normalized.Page.PageWidth, normalized.Page.PageHeight);
            if (span.Text.Length > 0 && span.Width > 0 && span.Height > 0)
            {
                spans.Add(span);
            }
        }
        return spans;
    }

    /// <summary>找与表格重叠面积最大的表格区域索引；无则 -1</summary>
    internal static int FindTableRegion(IReadOnlyList<DocumentLayoutRegion> regions, DocumentLayoutTable table)
    {
        var best = -1;
        var bestOverlap = 0d;
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            if (region.Kind != DocumentRegionKind.Table)
            {
                continue;
            }
            var overlap = Overlap(region.Left, region.Top, region.Right, region.Bottom,
                table.Left, table.Top, table.Right, table.Bottom);
            if (overlap > bestOverlap)
            {
                bestOverlap = overlap;
                best = index;
            }
        }
        return best;
    }

    /// <summary>图注配对：阅读序相邻且图在注上方的最近 <c>Figure</c>；无候选返回 -1。</summary>
    internal static int MatchFigure(IReadOnlyList<DocumentLayoutRegion> regions, int captionIndex, int[] position)
    {
        var caption = regions[captionIndex];
        var best = -1;
        var bestDistance = double.MaxValue;
        for (var index = 0; index < regions.Count; index++)
        {
            if (regions[index].Kind != DocumentRegionKind.Figure)
            {
                continue;
            }
            // 图片通常在图注上方；只允许“图在图注上方/水平对齐”的候选参与配对
            if (regions[index].Bottom > caption.Top + CaptionTolerance)
            {
                continue;
            }
            var distance = Math.Abs(regions[index].CenterX - caption.CenterX)
                           + Math.Abs(regions[index].CenterY - caption.CenterY);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = index;
            }
        }
        if (best < 0)
        {
            return -1;
        }
        return Math.Abs(position[best] - position[captionIndex]) == 1 ? best : -1;
    }

    /// <summary>区域内的文字按行拼接</summary>
    internal static string JoinRegion(IReadOnlyList<TextSpan> spans, DocumentLayoutRegion region)
    {
        var inside = spans
            .Where(span => InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom))
            .ToList();
        return inside.Count == 0
            ? string.Empty
            : string.Join('\n', PdfTextLines.GroupLines(inside).Select(line => line.Text));
    }

    /// <summary>框内最靠左上（先上后左）的片段</summary>
    internal static TextSpan? FirstSpanIn(IReadOnlyList<TextSpan> spans,
        double left, double top, double right, double bottom)
        => spans.Where(span => InBox(span.CenterX, span.CenterY, left, top, right, bottom))
            .OrderBy(span => span.Top).ThenBy(span => span.Left).FirstOrDefault();

    /// <summary>两矩形交集面积</summary>
    internal static double Overlap(double left, double top, double right, double bottom,
        double otherLeft, double otherTop, double otherRight, double otherBottom)
        => Math.Max(0, Math.Min(right, otherRight) - Math.Max(left, otherLeft)) * Math.Max(0, Math.Min(bottom, otherBottom) - Math.Max(top, otherTop));

    /// <summary>点是否落在矩形内（含边界）</summary>
    internal static bool InBox(double x, double y, double left, double top, double right, double bottom) => x >= left && x <= right && y >= top && y <= bottom;

    /// <summary>取首个非空行</summary>
    internal static string FirstLine(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }
        return string.Empty;
    }
}
