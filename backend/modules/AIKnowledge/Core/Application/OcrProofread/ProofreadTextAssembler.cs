using System.Text;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 按人工行结果重建全文与结构化片段：基线快照 + 稀疏差异页载荷 -&gt; 新的 <see cref="DocumentTextResult"/>。
/// <para>
/// 纯函数，零 IO、零时间读取。重建规则只有一句话：严格按页载荷 <c>items</c> 顺序遍历，
/// 连续且同组（或同为人工补录）的行合并为一个片段，锁定块原样输出基线片段。
/// </para>
/// </summary>
public static class ProofreadTextAssembler
{
    /// <summary>重建一篇文档的生效文本与媒体引用；超字符上限直接拒绝。</summary>
    public static ProofreadAssembledDocument Build(
        IReadOnlyList<AiKnowledgeOcrPageGeometry> pages,
        IReadOnlyList<AiKnowledgeOcrSectionProps> sectionProps,
        IReadOnlyList<AiKnowledgeOcrBaselineGroup> groups,
        IReadOnlyList<AiKnowledgeOcrProofreadPagePayload> draftPages,
        IReadOnlyList<DocumentMediaRef>? mediaRefs,
        IReadOnlyList<int> ocrPages,
        IReadOnlyList<int> unreadablePages,
        int maxDocumentChars)
    {
        if (sectionProps.Count != groups.Count)
        {
            throw new DomainException($"校对基线片段数（{sectionProps.Count}）与行组数（{groups.Count}）不一致");
        }

        var payloadByPage = draftPages.ToDictionary(payload => payload.Page);
        var pageNumbers = new SortedSet<int>(pages.Select(page => page.Page));
        foreach (var group in groups)
        {
            if (group.Page is int page)
            {
                pageNumbers.Add(page);
            }
        }
        foreach (var page in payloadByPage.Keys)
        {
            pageNumbers.Add(page);
        }

        var output = new List<OutputEntry>();
        var producedPages = new HashSet<int>();
        foreach (var page in pageNumbers)
        {
            if (payloadByPage.TryGetValue(page, out var payload))
            {
                ReplayPage(page, payload.Items, sectionProps, groups, output, producedPages);
                continue;
            }

            for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                if (groups[groupIndex].Page == page)
                {
                    EmitBaseline(groupIndex, sectionProps, output, producedPages);
                }
            }
        }

        // 无页码片段（附件追加等）不参与分页，统一缀在文尾。
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            if (groups[groupIndex].Page is null)
            {
                EmitBaseline(groupIndex, sectionProps, output, producedPages);
            }
        }

        var cursor = 0;
        foreach (var entry in output)
        {
            entry.Start = cursor;
            cursor += entry.Section.Text.Length + 1;
        }

        var fullText = string.Join("\n", output.Select(entry => entry.Section.Text));
        if (fullText.Length > maxDocumentChars)
        {
            throw new DomainException(
                $"校对后文本超过知识库索引字符上限（{maxDocumentChars} 字符），请减少补录内容");
        }

        var result = new DocumentTextResult(fullText, false, null)
        {
            Sections = output.Select(entry => entry.Section).ToArray(),
            OcrPages = ocrPages.OrderBy(page => page).ToArray(),
            UnreadablePages = unreadablePages.Where(page => !producedPages.Contains(page))
                .OrderBy(page => page).ToArray(),
            Note = BuildUnreadableNote(unreadablePages, producedPages)
        };
        return new ProofreadAssembledDocument(result, RemapMediaRefs(mediaRefs, sectionProps, output, fullText));
    }

    private static void ReplayPage(int page, IReadOnlyList<AiKnowledgeOcrProofreadItem> items,
        IReadOnlyList<AiKnowledgeOcrSectionProps> sectionProps, IReadOnlyList<AiKnowledgeOcrBaselineGroup> groups,
        List<OutputEntry> output, HashSet<int> producedPages)
    {
        var coveredGroups = new HashSet<int>();
        int? runGroup = null;
        List<AiKnowledgeOcrProofreadItem>? run = null;

        foreach (var item in items)
        {
            if (string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LockedSectionItemType,
                    StringComparison.Ordinal))
            {
                FlushRun();
                if (AiKnowledgeOcrBaselineBuilder.TryParseGroupKey(item.OriginGroupKey) is int lockedIndex
                    && lockedIndex >= 0 && lockedIndex < sectionProps.Count)
                {
                    coveredGroups.Add(lockedIndex);
                    EmitBaseline(lockedIndex, sectionProps, output, producedPages);
                }
                continue;
            }

            if (!string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LineItemType, StringComparison.Ordinal))
            {
                continue;
            }

            var groupKey = AiKnowledgeOcrBaselineBuilder.TryParseGroupKey(item.OriginGroupKey);
            if (groupKey is int index)
            {
                coveredGroups.Add(index);
            }
            if (run is not null && runGroup == groupKey)
            {
                run.Add(item);
                continue;
            }
            FlushRun();
            runGroup = groupKey;
            run = [item];
        }
        FlushRun();

        // 防御：载荷漏传锁定块或整组被剔除时，未被引用的基线组仍按原样保留。
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            if (groups[groupIndex].Page == page && !coveredGroups.Contains(groupIndex))
            {
                EmitBaseline(groupIndex, sectionProps, output, producedPages);
            }
        }

        void FlushRun()
        {
            if (run is null || run.Count == 0)
            {
                return;
            }
            var section = BuildLineSection(page, runGroup, run,
                runGroup is int index && index >= 0 && index < sectionProps.Count ? sectionProps[index] : null);
            if (section is not null)
            {
                output.Add(new OutputEntry(section, runGroup));
                producedPages.Add(page);
            }
            run = null;
            runGroup = null;
        }
    }

    private static DocumentSection? BuildLineSection(int page, int? groupIndex,
        IReadOnlyList<AiKnowledgeOcrProofreadItem> run, AiKnowledgeOcrSectionProps? props)
    {
        var texts = run.Select(item => item.Text?.Trim() ?? string.Empty)
            .Where(text => text.Length > 0)
            .ToArray();
        if (texts.Length == 0)
        {
            return null;
        }

        var text = string.Join("\n", texts);
        var resolvedKind = ResolveKind(props) ?? DocumentSectionKind.Body;
        var kind = props is not null && props.HasTableHtml ? DocumentSectionKind.Body : resolvedKind;
        var heading = kind == DocumentSectionKind.Title
            ? texts[0].Length <= AiKnowledgeOcrProofreadShape.MaxHeadingLength ? texts[0] : props?.Heading
            : props?.Heading;

        return new DocumentSection(
            text,
            heading,
            props?.HeadingLevel,
            page,
            null,
            run.FirstOrDefault(item => item.Top is not null)?.Top ?? props?.Top,
            run.FirstOrDefault(item => item.Left is not null)?.Left ?? props?.Left,
            kind,
            AverageScore(run) ?? props?.Confidence,
            props?.RegionLabel,
            props?.SemanticDescription,
            null);
    }

    private static void EmitBaseline(int groupIndex, IReadOnlyList<AiKnowledgeOcrSectionProps> sectionProps,
        List<OutputEntry> output, HashSet<int> producedPages)
    {
        var section = ToSection(sectionProps[groupIndex]);
        output.Add(new OutputEntry(section, groupIndex));
        if (section.Text.Length > 0 && sectionProps[groupIndex].Page is int page)
        {
            producedPages.Add(page);
        }
    }

    private static double? AverageScore(IReadOnlyList<AiKnowledgeOcrProofreadItem> run)
    {
        var scores = run.Select(item => item.Score).Where(score => score is not null).Select(score => score!.Value)
            .ToArray();
        return scores.Length == 0 ? null : scores.Average();
    }

    private static DocumentSection ToSection(AiKnowledgeOcrSectionProps props)
        => new(
            props.Text,
            props.Heading,
            props.HeadingLevel,
            props.Page,
            props.Html,
            props.Top,
            props.Left,
            ResolveKind(props) ?? DocumentSectionKind.Body,
            props.Confidence,
            props.RegionLabel,
            props.SemanticDescription,
            Media: null);

    private static DocumentSectionKind? ResolveKind(AiKnowledgeOcrSectionProps? props)
    {
        if (props is null)
        {
            return null;
        }
        return Enum.TryParse<DocumentSectionKind>(props.Kind, ignoreCase: true, out var kind) ? kind : null;
    }

    private static string? BuildUnreadableNote(IReadOnlyList<int> unreadablePages, HashSet<int> producedPages)
    {
        var remaining = unreadablePages.Where(page => !producedPages.Contains(page)).OrderBy(page => page).ToArray();
        if (remaining.Length == 0)
        {
            return null;
        }
        const int maxListed = 10;
        var listed = remaining.Length <= maxListed
            ? string.Join('、', remaining)
            : string.Join('、', remaining.Take(maxListed)) + " 等";
        return $"第 {listed} 页未能识别文字，内容可能不完整";
    }

    private static List<DocumentMediaRef> RemapMediaRefs(IReadOnlyList<DocumentMediaRef>? mediaRefs,
        IReadOnlyList<AiKnowledgeOcrSectionProps> sectionProps, List<OutputEntry> output, string fullText)
    {
        if (mediaRefs is null || mediaRefs.Count == 0 || output.Count == 0)
        {
            return [];
        }

        var baselineText = string.Join("\n", sectionProps.Select(props => props.Text));
        var regions = SectionRegions.Build(sectionProps.Select(ToSection).ToArray(), baselineText);
        var outputByGroup = new Dictionary<int, List<OutputEntry>>();
        foreach (var entry in output)
        {
            if (entry.SourceGroupIndex is not int group || entry.Section.Text.Length == 0)
            {
                continue;
            }
            if (!outputByGroup.TryGetValue(group, out var list))
            {
                outputByGroup[group] = list = [];
            }
            list.Add(entry);
        }

        var remapped = new List<DocumentMediaRef>(mediaRefs.Count);
        foreach (var reference in mediaRefs)
        {
            if (reference.EndPosition <= reference.StartPosition)
            {
                continue;
            }
            var regionIndex = FindRegion(regions, reference.StartPosition, reference.EndPosition);
            if (regionIndex < 0 || !outputByGroup.TryGetValue(regionIndex, out var candidates))
            {
                continue;
            }

            var target = candidates.FirstOrDefault(candidate =>
                             candidate.Section.Text.Contains(reference.AnchorText, StringComparison.Ordinal))
                         ?? candidates[0];
            var anchorIndex = target.Section.Text.IndexOf(reference.AnchorText, StringComparison.Ordinal);
            var start = anchorIndex >= 0 ? target.Start + anchorIndex : target.Start;
            var end = anchorIndex >= 0
                ? start + reference.AnchorText.Length
                : Math.Min(target.Start + target.Section.Text.Length,
                    start + Math.Max(1, reference.EndPosition - reference.StartPosition));
            end = Math.Min(end, fullText.Length);
            if (end <= start)
            {
                continue;
            }
            remapped.Add(reference with { StartPosition = start, EndPosition = end });
        }
        return remapped;
    }

    private static int FindRegion(List<SectionRegion> regions, int start, int end)
    {
        var fallback = -1;
        var fallbackOverlap = 0;
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            if (region.Start <= start && end <= region.End)
            {
                return index;
            }
            var overlap = Math.Min(region.End, end) - Math.Max(region.Start, start);
            if (overlap > fallbackOverlap)
            {
                fallback = index;
                fallbackOverlap = overlap;
            }
        }
        return fallback;
    }

    private sealed class OutputEntry(DocumentSection section, int? sourceGroupIndex)
    {
        public DocumentSection Section { get; } = section;

        public int? SourceGroupIndex { get; } = sourceGroupIndex;

        public int Start { get; set; }
    }
}
