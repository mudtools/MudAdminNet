using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// table 预设 + 库级行粒度：表格区域按「每 N 个数据行一片」切片，表头进 PrefixText（高亮只覆盖数据行）；
/// 其余区域走回退策略。无表格区域命中时返回 null，门面沿用既有整篇路径。
/// </summary>
internal static class TablePresetChunker
{
    public static List<TextChunk>? TryChunk(IReadOnlyList<DocumentSection> sections, string text,
        int rowsPerChunk, ChunkingOptions options, IChunkingStrategy fallback)
    {
        if (sections is not { Count: > 0 })
        {
            return null;
        }

        var regions = SectionRegions.Build(sections, text);
        if (regions.All(region => region.Kind != DocumentSectionKind.Table))
        {
            return null;
        }

        var result = new List<TextChunk>();
        foreach (var region in regions)
        {
            // 空正文区域由 RegionSemanticApplier 补占位块，此处跳过避免空串进策略。
            if (region.Length == 0)
            {
                continue;
            }

            if (region.Kind == DocumentSectionKind.Table
                && TableRowGrouper.TryGroupByRowCount(text, region.Start, region.End, rowsPerChunk,
                    out var slices))
            {
                // 表格上下文：把表格前的相邻正文作为固定前缀携带，默认 0 不改变既有表头前缀行为。
                var contextPrefix = PrecedingText.Resolve(text, region.Start, options.TableContextSize);
                foreach (var slice in slices)
                {
                    var prefix = contextPrefix + slice.Prefix;
                    result.Add(new TextChunk
                    {
                        // 坐标契约：Text == PrefixText + text[Start..End]，前缀只出现一次。
                        Text = prefix + text[slice.Span.Start..slice.Span.End],
                        PrefixText = prefix,
                        ChunkIndex = result.Count,
                        StartPosition = slice.Span.Start,
                        EndPosition = slice.Span.End,
                        Heading = region.Heading,
                        HeadingLevel = region.HeadingLevel,
                        Page = region.Page,
                        Top = region.Top,
                        Left = region.Left,
                        SemanticDescription = region.SemanticDescription,
                        RegionLabel = region.RegionLabel,
                        ContentKind = MudAdmin.Modules.AiKnowledge.Domain.ChunkContentKind.Table
                    });
                }

                continue;
            }

            var body = text[region.Start..region.End];
            foreach (var chunk in fallback.Chunk(body,
                         options with { OverlapChars = 0, OverlappedPercent = null }))
            {
                result.Add(chunk with
                {
                    ChunkIndex = result.Count,
                    StartPosition = region.Start + chunk.StartPosition,
                    EndPosition = region.Start + chunk.EndPosition,
                    Heading = region.Heading,
                    HeadingLevel = region.HeadingLevel,
                    Page = region.Page,
                    Top = region.Top,
                    Left = region.Left,
                    SemanticDescription = region.SemanticDescription ?? chunk.SemanticDescription,
                    RegionLabel = region.RegionLabel ?? chunk.RegionLabel
                });
            }
        }

        return result;
    }

}
