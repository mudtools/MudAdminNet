using System.Text;

using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 区域语义：把视觉模型产出的区域描述送进关键词通道，并为「空正文区域」补一块占位分段。
/// 缺这一步，纯图形/空表区域在索引里既无正文也无关键词，图内信息永远召不回；
/// 而策略只看正文，天然会跳过空区域，所以必须在分块出口统一补齐。
/// </summary>
internal static class RegionSemanticApplier
{
    public static IReadOnlyList<TextChunk> Apply(IReadOnlyList<DocumentSection> sections, string fullText,
        IReadOnlyList<TextChunk> source)
    {
        if (sections is not { Count: > 0 })
        {
            return source;
        }
        var described = SectionRegions.Build(sections, fullText)
            .Where(region => !string.IsNullOrWhiteSpace(region.SemanticDescription))
            .ToArray();
        if (described.Length == 0)
        {
            return source;
        }

        var placeholders = described.Where(region => region.Length == 0).ToArray();
        var result = new List<TextChunk>(source.Count + placeholders.Length);
        var pendingKeywords = new StringBuilder();
        var placeholderIndex = 0;
        var regionIndex = 0;
        foreach (var chunk in source.OrderBy(item => item.StartPosition))
        {
            while (placeholderIndex < placeholders.Length
                   && placeholders[placeholderIndex].Start < chunk.StartPosition)
            {
                result.Add(CreatePlaceholder(placeholders[placeholderIndex]));
                placeholderIndex++;
            }

            // 区域两两不重叠且按坐标有序，因此可以双指针推进：完全落在当前块之前的直接跳过。
            while (regionIndex < described.Length && described[regionIndex].End <= chunk.StartPosition)
            {
                regionIndex++;
            }
            pendingKeywords.Clear();
            for (var index = regionIndex;
                 index < described.Length && described[index].Start < chunk.EndPosition;
                 index++)
            {
                AppendKeyword(pendingKeywords, described[index].SemanticDescription);
            }

            result.Add(pendingKeywords.Length == 0
                ? chunk
                : chunk with { Keywords = pendingKeywords.ToString() });
        }

        // 空区域位于文档末尾（其后没有正文块）时在此收尾，避免静默丢失。
        while (placeholderIndex < placeholders.Length)
        {
            result.Add(CreatePlaceholder(placeholders[placeholderIndex]));
            placeholderIndex++;
        }

        for (var index = 0; index < result.Count; index++)
        {
            result[index] = result[index] with { ChunkIndex = index };
        }
        return result;
    }

    private static void AppendKeyword(StringBuilder builder, string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return;
        }
        if (builder.Length > 0)
        {
            builder.Append(',');
        }
        builder.Append(RegionKeywordText(description));
    }

    /// <summary>
    /// 占位块：正文为空、坐标零长，靠 Keywords/SemanticDescription 才可检索。
    /// 描述不写进 Text（Text 必须是原文精确子串），否则引用会把模型的话当原文回链。
    /// </summary>
    private static TextChunk CreatePlaceholder(SectionRegion region) => new()
    {
        Text = string.Empty,
        PrefixText = string.Empty,
        ChunkIndex = 0,
        StartPosition = region.Start,
        EndPosition = region.End,
        Heading = region.Heading,
        HeadingLevel = region.HeadingLevel,
        Page = region.Page,
        Top = region.Top,
        Left = region.Left,
        IsVisible = true,
        SemanticDescription = region.SemanticDescription,
        RegionLabel = region.RegionLabel,
        Keywords = RegionKeywordText(region.SemanticDescription),
        ContentKind = MudAdmin.Modules.AiKnowledge.Domain.ChunkContentKind.Placeholder
    };

    /// <summary>
    /// 描述转关键词列文本：只压平换行/空白，不做分词——关键词通道按子串命中打分，切碎会制造二元组噪声。
    /// </summary>
    private static string? RegionKeywordText(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }
        return string.Join(' ', description
            .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }
}
