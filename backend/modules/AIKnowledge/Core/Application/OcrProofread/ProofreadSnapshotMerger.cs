namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 快照换代时的载荷对齐纯函数：把基于旧机器基线的差异页草稿/发布载荷按页 LCS 合并到新基线，
/// 未修改页不参与，锁定块按序重指向新组。草稿保存与重跑完成后的校对稿迁移共用同一实现。
/// </summary>
internal static class ProofreadSnapshotMerger
{
    /// <summary>按页合并旧载荷到新机器基线：未修改页不参与，锁定块按序重指向新组。</summary>
    public static List<AiKnowledgeOcrProofreadPagePayload> MergePages(string oldGroupsJson,
        IReadOnlyList<AiKnowledgeOcrBaselineGroup> newGroups,
        IReadOnlyList<AiKnowledgeOcrProofreadPagePayload> pages)
    {
        var oldGroups = ProofreadJson.DecodeGroups(oldGroupsJson);
        var result = new List<AiKnowledgeOcrProofreadPagePayload>();
        foreach (var page in pages)
        {
            var baseLines = FlattenEditableLines(oldGroups, page.Page);
            var theirsLines = FlattenEditableLines(newGroups, page.Page);
            if (baseLines.Length == 0 && theirsLines.Length == 0)
            {
                continue;
            }
            var merged = ProofreadMergeService.Merge(baseLines, page.Items, theirsLines);
            result.Add(new AiKnowledgeOcrProofreadPagePayload(page.Page, merged.OrderChanged,
                RemapLockedGroups(merged.Items, oldGroups, newGroups, page.Page)));
        }
        return result;
    }

    private static AiKnowledgeOcrBaselineLine[] FlattenEditableLines(
        IReadOnlyList<AiKnowledgeOcrBaselineGroup> groups, int page)
        => groups.Where(group => group.Page == page && !group.Locked)
            .SelectMany(group => group.Lines)
            .ToArray();

    /// <summary>锁定块按页内锁定组出现顺序重指向新基线下标；新基线已无对应块时丢弃。</summary>
    private static List<AiKnowledgeOcrProofreadItem> RemapLockedGroups(
        IReadOnlyList<AiKnowledgeOcrProofreadItem> items,
        IReadOnlyList<AiKnowledgeOcrBaselineGroup> oldGroups,
        IReadOnlyList<AiKnowledgeOcrBaselineGroup> newGroups, int page)
    {
        var oldLocked = oldGroups.Where(group => group.Page == page && group.Locked)
            .Select(group => group.GroupIndex).ToArray();
        var newLocked = newGroups.Where(group => group.Page == page && group.Locked)
            .Select(group => group.GroupIndex).ToArray();
        var result = new List<AiKnowledgeOcrProofreadItem>(items.Count);
        foreach (var item in items)
        {
            if (!string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LockedSectionItemType,
                    StringComparison.Ordinal))
            {
                result.Add(item);
                continue;
            }
            var oldIndex = Array.IndexOf(oldLocked,
                AiKnowledgeOcrBaselineBuilder.TryParseGroupKey(item.OriginGroupKey) ?? -1);
            if (oldIndex < 0 || oldIndex >= newLocked.Length)
            {
                continue;
            }
            result.Add(item with
            {
                OriginGroupKey = AiKnowledgeOcrBaselineBuilder.GroupKey(newLocked[oldIndex])
            });
        }
        return result;
    }
}
