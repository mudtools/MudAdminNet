using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Layout;
using MudAdmin.Documents.Extraction.Tables;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>
/// 区域 / 片段装配纯函数：按区域成段、表格与印章定位、图注吸附、阅读序输出、坐标逆映射；无状态。
/// </summary>
internal static class PdfRegionAssembler
{
    /// <summary>图注配对时允许“图片底边”高出“图注顶边”的垂直容差（pt）：图注通常在图下方一行内。</summary>
    private const double CaptionTolerance = 24;

    /// <summary>
    /// 区域级装配：有版面时按区域成段并带 <see cref="DocumentSection.Kind"/>；无版面时退化为整页单段，避免“模型缺失=内容消失”。
    /// </summary>
    internal static List<DocumentSection> Assemble(string pageText, IReadOnlyList<TextSpan> spans,
        DocumentLayoutPage? layout, DocumentNormalizedPage? normalized, int pageNumber, DocumentPageImage pageImage,
        DocumentExtractionLimits limits, IReadOnlyDictionary<int, string> sealTexts, PdfPageTally tally,
        Dictionary<DocumentLayoutRegion, string>? regionDescriptions)
    {
        string? DescriptionOf(DocumentLayoutRegion? region)
            => region is not null && regionDescriptions is not null
               && regionDescriptions.TryGetValue(region, out var text)
                ? text
                : null;

        if (layout is null || layout.Regions.Count == 0)
        {
            // 无结构：整页文本单段，坐标取首个片段（若有）
            var first = spans.Count == 0 ? null : spans.OrderBy(span => span.Top).ThenBy(span => span.Left).First();
            (double? Top, double? Left)? point = first is null ? null : ToOutput(first, normalized);
            return pageText.Length == 0
                ? []
                : [WithConfidence(new DocumentSection(pageText, Page: pageNumber, Top: point?.Top, Left: point?.Left),
                    spans)];
        }

        var sections = new List<DocumentSection>();
        var regions = layout.Regions;
        var consumed = new bool[regions.Count];
        var tableSections = new Dictionary<int, DocumentSection>();

        // ① 表格：官方 Merge（结构可用）→ 无线表聚类回退 → 区域文本（内容不丢）
        var tableBounds = new List<DocumentLayoutTable>();
        foreach (var table in layout.Tables ?? [])
        {
            var regionIndex = FindTableRegion(regions, table);
            if (regionIndex >= 0)
            {
                consumed[regionIndex] = true;
            }
            tableBounds.Add(table);

            var tableText = string.Empty;
            string? tableHtml = null;
            var produced = false;
            if (table.Structure is not null && table.RowCount > 1 && table.ColumnCount > 1
                && TableOfficialRenderer.TryRender(table, spans, pageImage.PageWidth, pageImage.PageHeight,
                    pageImage.PixelWidth, pageImage.PixelHeight, out var html, out var text))
            {
                tableText = text;
                tableHtml = html;
                produced = true;
            }
            else if (table.Kind == DocumentTableKind.Wireless)
            {
                var grid = TableWirelessText.Build(table, spans);
                if (grid is not null)
                {
                    tableText = grid;
                    produced = true;
                }
            }

            if (!produced)
            {
                tally.Reason("table-degraded");
                var regionText = regionIndex >= 0 ? JoinRegion(spans, regions[regionIndex]) : string.Empty;
                if (regionText.Length > 0)
                {
                    var degraded = WithConfidence(new DocumentSection(regionText, Page: pageNumber,
                        Top: regions[regionIndex].Top, Left: regions[regionIndex].Left,
                        Kind: DocumentSectionKind.Table,
                        RegionLabel: regions[regionIndex].RawLabel,
                        SemanticDescription: DescriptionOf(regions[regionIndex])),
                        regionIndex >= 0 ? SpansInRegion(spans, regions[regionIndex]) : null);
                    if (regionIndex >= 0)
                    {
                        tableSections[regionIndex] = degraded;
                    }
                    else
                    {
                        sections.Add(degraded);
                    }
                }
                continue;
            }

            var anchor = FirstSpanIn(spans, table.Left, table.Top, table.Right, table.Bottom);
            var section = WithConfidence(
                new DocumentSection(tableText, Page: pageNumber, Html: tableHtml,
                    Top: anchor?.Top ?? table.Top, Left: anchor?.Left ?? table.Left,
                    Kind: DocumentSectionKind.Table,
                    RegionLabel: regionIndex >= 0 ? regions[regionIndex].RawLabel : null,
                    SemanticDescription: regionIndex >= 0 ? DescriptionOf(regions[regionIndex]) : null),
                regionIndex >= 0 ? SpansInRegion(spans, regions[regionIndex]) : null);
            if (regionIndex >= 0)
            {
                tableSections[regionIndex] = section;
            }
            else
            {
                sections.Add(section);
            }
            tally.TableCount++;
        }

        // 表格与印章区域内文字不进正文（已被结构化片段吸收）
        var bodySpans = spans
            .Where(span => !tableBounds.Any(table => InBox(span.CenterX, span.CenterY,
                table.Left, table.Top, table.Right, table.Bottom)))
            .ToList();

        // ② 印章：识别结果由调用方预先算好（异步），此处只做去重与定位
        var sealSections = new Dictionary<int, DocumentSection>();
        foreach (var (index, sealText) in sealTexts)
        {
            if (index < 0 || index >= regions.Count || string.IsNullOrWhiteSpace(sealText))
            {
                continue;
            }
            var region = regions[index];
            // 印章文字已出现在整页 OCR 行里：以印章识别结果为准，不重复进正文
            bodySpans.RemoveAll(span => InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom));
            sealSections[index] = new DocumentSection(sealText, Page: pageNumber,
                Top: region.Top, Left: region.Left, Kind: DocumentSectionKind.Seal,
                RegionLabel: region.RawLabel, SemanticDescription: DescriptionOf(region));
            tally.SealCount++;
            consumed[index] = true;
        }

        // ③ 图注吸附：图片在图注上方且阅读序相邻 → 合并为一段；否则各自成段
        var figureMerges = new Dictionary<int, DocumentSection>();
        var order = RegionOrderer.Order(regions);
        var position = new int[regions.Count];
        for (var i = 0; i < order.Count; i++)
        {
            position[order[i]] = i;
        }
        for (var index = 0; index < regions.Count; index++)
        {
            if (regions[index].Kind != DocumentRegionKind.FigureCaption || consumed[index])
            {
                continue;
            }
            var figureIndex = MatchFigure(regions, index, position);
            if (figureIndex < 0)
            {
                continue;
            }
            var figureInside = SpansInRegion(bodySpans, regions[figureIndex]);
            var captionInside = SpansInRegion(bodySpans, regions[index]);
            var figureText = string.Join('\n', PdfTextLines.GroupLines(figureInside).Select(line => line.Text));
            var captionText = string.Join('\n', PdfTextLines.GroupLines(captionInside).Select(line => line.Text));
            if (figureText.Length == 0 && captionText.Length == 0)
            {
                continue;
            }
            var text = figureText.Length == 0 ? captionText
                : captionText.Length == 0 ? figureText
                : figureText + "\n" + captionText;
            var heading = captionText.Length == 0 ? null : FirstLine(captionText);
            figureMerges[figureIndex] = WithConfidence(new DocumentSection(text, heading, Page: pageNumber,
                    Top: regions[figureIndex].Top, Left: regions[figureIndex].Left,
                    Kind: DocumentSectionKind.Figure),
                MergeSpans(figureInside, captionInside));
            consumed[index] = true;
            consumed[figureIndex] = true;
            bodySpans.RemoveAll(span => InBox(span.CenterX, span.CenterY,
                regions[index].Left, regions[index].Top, regions[index].Right, regions[index].Bottom));
            bodySpans.RemoveAll(span => InBox(span.CenterX, span.CenterY,
                regions[figureIndex].Left, regions[figureIndex].Top,
                regions[figureIndex].Right, regions[figureIndex].Bottom));
        }

        // ④ 主脊顺序输出
        foreach (var index in order)
        {
            var region = regions[index];
            if (tableSections.TryGetValue(index, out var tableSection))
            {
                sections.Add(WithOutputPoint(tableSection, region, normalized));
                continue;
            }
            if (sealSections.TryGetValue(index, out var sealSection))
            {
                sections.Add(WithOutputPoint(sealSection, region, normalized));
                continue;
            }
            if (figureMerges.TryGetValue(index, out var merged))
            {
                sections.Add(WithOutputPoint(merged, region, normalized));
                continue;
            }
            if (consumed[index])
            {
                continue;
            }

            var inside = SpansInRegion(bodySpans, region);
            var text = string.Join('\n', PdfTextLines.GroupLines(inside).Select(line => line.Text));
            switch (region.Kind)
            {
                case DocumentRegionKind.HeaderFooter:
                    continue;
                case DocumentRegionKind.PageNumber:
                    // 页码需过形状守卫：表格里的短数字被误标时不能丢正文（R8/P2）
                    if (text.Length == 0
                        || PageNumberGuard.IsPageNumber(text, pageImage.PageHeight, region.Top, region.Bottom))
                    {
                        continue;
                    }
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber), inside),
                        region, normalized));
                    continue;
                case DocumentRegionKind.Table:
                    // 无结构网格的表格区域：按区域文本输出，语义仍是表格。
                    // 无文字时也必产出（带 RegionLabel），避免整页表格静默消失。
                    if (text.Length > 0)
                    {
                        tally.Reason("table-structure-unavailable");
                    }
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber,
                        Kind: DocumentSectionKind.Table, RegionLabel: region.RawLabel,
                        SemanticDescription: DescriptionOf(region)), inside), region, normalized));
                    continue;
                case DocumentRegionKind.Figure:
                    // 图形内文字无条件保留（不依赖图注配对，R3）；无文字同样必产出
                    tally.FigureCount++;
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber,
                        Kind: DocumentSectionKind.Figure, RegionLabel: region.RawLabel,
                        SemanticDescription: DescriptionOf(region)), inside), region, normalized));
                    continue;
                case DocumentRegionKind.Seal:
                    // 印章识别失败/关闭：按正文保留（不丢文字）；无文字时以区域标签占位
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber,
                        Kind: DocumentSectionKind.Seal, RegionLabel: region.RawLabel,
                        SemanticDescription: DescriptionOf(region)), inside), region, normalized));
                    continue;
                case DocumentRegionKind.Title:
                    if (text.Length == 0)
                    {
                        continue;
                    }
                    var heading = FirstLine(text);
                    var level = HeadingGuards.TryInferLevel(heading)
                                ?? DocumentLayoutAnalyzer.TitleLevel(region.RawLabel);
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, heading, level, pageNumber,
                        Kind: DocumentSectionKind.Title), inside), region, normalized));
                    continue;
                default:
                    if (text.Length == 0)
                    {
                        continue;
                    }
                    sections.Add(WithOutputPoint(WithConfidence(new DocumentSection(text, Page: pageNumber,
                        Kind: ToSectionKind(region.Kind)), inside), region, normalized));
                    continue;
            }
        }

        // ⑤ 未归属任何区域的片段：追加到页尾，绝不丢弃（版面漏检的正文比错序更严重）
        var orphanSpans = bodySpans
            .Where(span => !regions.Any(region => InBox(span.CenterX, span.CenterY,
                region.Left, region.Top, region.Right, region.Bottom)))
            .ToList();
        if (orphanSpans.Count > 0)
        {
            var orphanText = string.Join('\n', PdfTextLines.GroupLines(orphanSpans).Select(line => line.Text));
            if (orphanText.Length > 0)
            {
                var point = ToOutput(orphanSpans[0], normalized);
                sections.Add(WithConfidence(new DocumentSection(orphanText, Page: pageNumber,
                    Top: point.Top, Left: point.Left), orphanSpans));
            }
        }

        //质量指标：空正文的图形/表格/印章区域若连语义描述也没有，就是真的“索引里不存在”了。
        // 该计数只进诊断（DescribedRegionCount/SkippedRegionCount），用于解释“为什么图搜不到”。
        foreach (var section in sections)
        {
            if (section.Kind is DocumentSectionKind.Figure or DocumentSectionKind.Table
                or DocumentSectionKind.Seal
                && section.Text.Length == 0 && string.IsNullOrEmpty(section.SemanticDescription))
            {
                tally.SkippedRegionCount++;
            }
        }

        return sections;
    }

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
            };
        }
        var bounds = normalized.ToSourceBounds(region.Left, region.Top, region.Right, region.Bottom);
        return section with { Top = bounds.Top, Left = bounds.Left };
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
        => Math.Max(0, Math.Min(right, otherRight) - Math.Max(left, otherLeft))
           * Math.Max(0, Math.Min(bottom, otherBottom) - Math.Max(top, otherTop));

    /// <summary>点是否落在矩形内（含边界）</summary>
    internal static bool InBox(double x, double y, double left, double top, double right, double bottom)
        => x >= left && x <= right && y >= top && y <= bottom;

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
