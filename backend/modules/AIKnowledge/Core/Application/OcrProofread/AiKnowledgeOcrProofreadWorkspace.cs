using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// 校对工作区组装纯函数：基线快照 + 稀疏草稿 -> 编辑器元信息与当前页生效行。
/// 生效行严格取草稿页（服务端已合并好），无草稿页回退基线行，前端不做二次合并。
/// </summary>
internal static class AiKnowledgeOcrProofreadWorkspace
{
    /// <summary>组装工作区；<paramref name="requestedPage"/> 缺省取首个低置信页。</summary>
    public static AiKnowledgeOcrProofreadWorkspaceVo Build(
        AiKnowledgeDocument document,
        IReadOnlyList<AiKnowledgeOcrPageGeometry> pages,
        IReadOnlyList<AiKnowledgeOcrBaselineGroup> groups,
        IReadOnlyList<AiKnowledgeOcrSectionProps> props,
        IReadOnlyList<AiKnowledgeOcrProofreadPagePayload> draftPages,
        bool hasUnpublishedDraft,
        IReadOnlyList<int> reviewedPages,
        bool hasActiveProofread,
        int correctionVersion,
        double lowConfidenceThreshold,
        int? requestedPage)
    {
        var draftByPage = draftPages.ToDictionary(page => page.Page);
        var modifiedPages = draftPages.Select(page => page.Page).OrderBy(page => page).ToArray();
        var ocrPages = ParsePages(document.OcrPages);
        var unreadablePages = ParsePages(document.UnreadablePages)
            .Where(page => !draftByPage.ContainsKey(page))
            .OrderBy(page => page)
            .ToArray();
        var lowConfidencePages = ParsePages(document.LowConfidencePages);
        var currentPage = ResolveCurrentPage(requestedPage, lowConfidencePages, ocrPages, pages.Count);
        var geometry = pages.FirstOrDefault(page => page.Page == currentPage);

        var items = draftByPage.TryGetValue(currentPage, out var draft)
            ? draft.Items.Select(ToVo).ToList()
            : GetBaselineItemVos(groups, currentPage, props);
        return new AiKnowledgeOcrProofreadWorkspaceVo
        {
            KnowledgeId = document.KnowledgeId,
            DocumentId = document.Id,
            FileName = document.FileName,
            ProofreadStatus = document.ProofreadStatus,
            ProofreadSyncStatus = document.ProofreadSyncStatus,
            ProofreadSyncError = document.ProofreadSyncError,
            HasActiveProofread = hasActiveProofread,
            HasUnpublishedDraft = hasUnpublishedDraft,
            Version = correctionVersion,
            PageCount = pages.Count,
            CurrentPage = currentPage,
            OcrPages = ocrPages,
            UnreadablePages = unreadablePages,
            LowConfidencePages = lowConfidencePages,
            ModifiedPages = modifiedPages,
            ReviewedPages = reviewedPages,
            OcrAverageConfidence = document.OcrAverageConfidence,
            PageWidth = geometry?.Width ?? 0,
            PageHeight = geometry?.Height ?? 0,
            LowConfidenceThreshold = lowConfidenceThreshold,
            Items = items,
        };
    }

    /// <summary>
    /// 基线页行项直接投影为 VO：与 <see cref="GetBaselineItems"/> 同构，
    /// 额外为可转换表格锁定块附带只读行明细，避免草稿载荷被锁定块行数据撑大。
    /// </summary>
    private static List<AiKnowledgeOcrProofreadItemVo> GetBaselineItemVos(
        IReadOnlyList<AiKnowledgeOcrBaselineGroup> groups, int page,
        IReadOnlyList<AiKnowledgeOcrSectionProps> props)
    {
        var items = new List<AiKnowledgeOcrProofreadItemVo>();
        foreach (var group in groups.Where(group => group.Page == page))
        {
            if (group.Locked)
            {
                items.Add(new AiKnowledgeOcrProofreadItemVo
                {
                    ItemType = AiKnowledgeOcrProofreadShape.LockedSectionItemType,
                    OriginGroupKey = AiKnowledgeOcrBaselineBuilder.GroupKey(group.GroupIndex),
                    OriginLineIds = [],
                    Text = string.Empty,
                    Left = null,
                    Top = null,
                    Right = null,
                    Bottom = null,
                    Score = null,
                    Origin = AiKnowledgeOcrProofreadShape.OriginBaseline,
                    Modified = false,
                    NeedsReview = false,
                    LockedKind = PropsKind(props, group.GroupIndex),
                    ConvertibleTable = PropsConvertibleTable(props, group.GroupIndex),
                    TableLines = group.Lines.Select(line => new AiKnowledgeOcrProofreadTableLineVo
                    {
                        Text = line.Text,
                        Left = line.Left,
                        Top = line.Top,
                        Right = line.Right,
                        Bottom = line.Bottom,
                        Score = line.Score
                    }).ToArray()
                });
                continue;
            }
            items.AddRange(group.Lines.Select(line => new AiKnowledgeOcrProofreadItemVo
            {
                ItemType = AiKnowledgeOcrProofreadShape.LineItemType,
                OriginGroupKey = AiKnowledgeOcrBaselineBuilder.GroupKey(group.GroupIndex),
                OriginLineIds = [line.LineId],
                Text = line.Text,
                Left = line.Left,
                Top = line.Top,
                Right = line.Right,
                Bottom = line.Bottom,
                Score = line.Score,
                Origin = AiKnowledgeOcrProofreadShape.OriginBaseline,
                Modified = false,
                NeedsReview = false,
                LockedKind = null,
                ConvertibleTable = false
            }));
        }
        return items;
    }

    /// <summary>基线页行项：锁定组输出锁定卡片，可编辑组按行展开。</summary>
    public static IReadOnlyList<AiKnowledgeOcrProofreadItem> GetBaselineItems(
        IReadOnlyList<AiKnowledgeOcrBaselineGroup> groups, int page,
        IReadOnlyList<AiKnowledgeOcrSectionProps> props)
    {
        var items = new List<AiKnowledgeOcrProofreadItem>();
        foreach (var group in groups.Where(group => group.Page == page))
        {
            if (group.Locked)
            {
                items.Add(new AiKnowledgeOcrProofreadItem(
                    AiKnowledgeOcrProofreadShape.LockedSectionItemType,
                    AiKnowledgeOcrBaselineBuilder.GroupKey(group.GroupIndex),
                    [],
                    string.Empty,
                    null, null, null, null, null,
                    AiKnowledgeOcrProofreadShape.OriginBaseline,
                    false,
                    false,
                    PropsKind(props, group.GroupIndex),
                    PropsConvertibleTable(props, group.GroupIndex)));
                continue;
            }
            items.AddRange(group.Lines.Select(line => new AiKnowledgeOcrProofreadItem(
                AiKnowledgeOcrProofreadShape.LineItemType,
                AiKnowledgeOcrBaselineBuilder.GroupKey(group.GroupIndex),
                [line.LineId],
                line.Text,
                line.Left,
                line.Top,
                line.Right,
                line.Bottom,
                line.Score,
                AiKnowledgeOcrProofreadShape.OriginBaseline,
                false,
                false,
                null,
                false)));
        }
        return items;
    }

    /// <summary>页内全部基线行 ID，供保存草稿时校验 originLineIds 归属。</summary>
    public static HashSet<string> GetPageLineIds(IReadOnlyList<AiKnowledgeOcrBaselineGroup> groups, int page)
        => groups.Where(group => group.Page == page && !group.Locked)
            .SelectMany(group => group.Lines)
            .Select(line => line.LineId)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>页内锁定组的下标集合，供校验 lockedSection 的 groupKey 归属。</summary>
    public static HashSet<int> GetLockedGroupIndexes(IReadOnlyList<AiKnowledgeOcrBaselineGroup> groups, int page)
        => groups.Where(group => group.Page == page && group.Locked)
            .Select(group => group.GroupIndex)
            .ToHashSet();

    /// <summary>解析逗号分隔升序页码清单；空白返回空集。</summary>
    public static IReadOnlyList<int> ParsePages(string? pages)
    {
        if (string.IsNullOrWhiteSpace(pages))
        {
            return [];
        }
        return pages.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => int.TryParse(part, out var page) ? page : (int?)null)
            .Where(page => page is > 0)
            .Select(page => page!.Value)
            .Distinct()
            .OrderBy(page => page)
            .ToArray();
    }

    /// <summary>把页码集合编码为逗号分隔升序字符串；空集返回 null。</summary>
    public static string? EncodePages(IReadOnlyCollection<int> pages)
        => pages.Count == 0 ? null : string.Join(",", pages.OrderBy(page => page));

    /// <summary>领域编辑项转 VO；仅投影展示字段。</summary>
    public static AiKnowledgeOcrProofreadItemVo ToVo(AiKnowledgeOcrProofreadItem item) => new()
    {
        ItemType = item.ItemType,
        OriginGroupKey = item.OriginGroupKey,
        OriginLineIds = item.OriginLineIds,
        Text = item.Text,
        Left = item.Left,
        Top = item.Top,
        Right = item.Right,
        Bottom = item.Bottom,
        Score = item.Score,
        Origin = item.Origin,
        Modified = item.Modified,
        NeedsReview = item.NeedsReview,
        LockedKind = item.LockedKind,
        ConvertibleTable = item.ConvertibleTable
    };

    private static int ResolveCurrentPage(int? requestedPage, IReadOnlyList<int> lowConfidencePages,
        IReadOnlyList<int> ocrPages, int pageCount)
    {
        if (pageCount <= 0)
        {
            return 1;
        }
        if (requestedPage is { } explicitPage)
        {
            return Math.Clamp(explicitPage, 1, pageCount);
        }
        var fallback = lowConfidencePages.Count > 0
            ? lowConfidencePages[0]
            : ocrPages.Count > 0
                ? ocrPages[0]
                : 1;
        return Math.Clamp(fallback, 1, pageCount);
    }

    private static string? PropsKind(IReadOnlyList<AiKnowledgeOcrSectionProps> props, int groupIndex)
        => groupIndex >= 0 && groupIndex < props.Count ? props[groupIndex].Kind : null;

    private static bool PropsConvertibleTable(IReadOnlyList<AiKnowledgeOcrSectionProps> props, int groupIndex)
        => groupIndex >= 0 && groupIndex < props.Count && props[groupIndex].HasTableHtml;
}
