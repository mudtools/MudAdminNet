using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Indexing;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 普通重跑保留人工校对时的文本合并：新机器基线 + 已发布稀疏差异页 -> 生效全文与媒体引用。
/// <para>
/// 纯函数，零 IO、零时间读取；按页做三方 LCS 合并后复用装配器重建片段，
/// 保证产出文本与「校对增量发布」通道完全同构。
/// </para>
/// </summary>
internal static class ProofreadIndexTextAssembler
{
    /// <summary>
    /// 合并已发布校对并返回重建结果、媒体引用、本次生效载荷指纹与新基线视角的合并页载荷；
    /// 无有效载荷时原样返回机器结果（合并页为空）。
    /// </summary>
    public static (DocumentTextResult Result, IReadOnlyList<DocumentMediaRef>? MediaRefs, string PayloadHash,
        IReadOnlyList<AiKnowledgeOcrProofreadPagePayload> MergedPages)
        ApplyPublished(DocumentTextResult extracted, IReadOnlyList<DocumentMediaRef>? mediaRefs,
        AiKnowledgeOcrSnapshot snapshot, AiKnowledgeOcrCorrection correction, int maxDocumentChars)
    {
        var publishedPages = ProofreadJson.DecodePayload(correction.PublishedJson);
        if (publishedPages.Count == 0)
        {
            return (extracted, mediaRefs, IndexDigest.NoProofreadHash, []);
        }

        var built = AiKnowledgeOcrBaselineBuilder.Build(extracted, mediaRefs);
        var pages = ProofreadJson.DecodePages(built.PagesJson);
        var sectionProps = ProofreadJson.DecodeSectionProps(built.SectionPropsJson);
        var groups = ProofreadJson.DecodeGroups(built.GroupsJson);
        var baselineGroups = ProofreadJson.DecodeGroups(snapshot.GroupsJson);
        var payloadByPage = publishedPages.ToDictionary(payload => payload.Page);
        var pageNumbers = new SortedSet<int>(pages.Select(page => page.Page));
        foreach (var group in baselineGroups.Where(group => group.Page is int page))
        {
            pageNumbers.Add(group.Page!.Value);
        }

        var mergedPages = new List<AiKnowledgeOcrProofreadPagePayload>();
        foreach (var page in pageNumbers)
        {
            var baseLines = baselineGroups.Where(group => group.Page == page)
                .OrderBy(group => group.GroupIndex).SelectMany(group => group.Lines).ToArray();
            var theirsLines = groups.Where(group => group.Page == page)
                .OrderBy(group => group.GroupIndex).SelectMany(group => group.Lines).ToArray();
            if (baseLines.Length == 0 && theirsLines.Length == 0)
            {
                continue;
            }
            var items = payloadByPage.GetValueOrDefault(page)?.Items ?? [];
            var merged = ProofreadMergeService.Merge(baseLines, items, theirsLines);
            if (merged.Items.Count > 0)
            {
                mergedPages.Add(new AiKnowledgeOcrProofreadPagePayload(page, merged.OrderChanged, merged.Items));
            }
        }

        var assembled = ProofreadTextAssembler.Build(pages, sectionProps, groups, mergedPages, mediaRefs,
            extracted.OcrPages, extracted.UnreadablePages, maxDocumentChars);
        return (assembled.Result, assembled.MediaRefs, ProofreadJson.ComputePayloadHash(mergedPages), mergedPages);
    }
}
