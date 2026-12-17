using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 页内坐标回填：仅当块起点恰好是某片段起点时落 Top/Left，其余留空。
/// </summary>
internal static class ChunkCoordinateFiller
{
    public static IReadOnlyList<TextChunk> Fill(IReadOnlyList<DocumentSection> sections, string fullText,
        IReadOnlyList<TextChunk> source)
    {
        if (sections is not { Count: > 0 })
        {
            return source;
        }
        var regions = SectionRegions.Build(sections, fullText);
        var result = new List<TextChunk>(source.Count);
        foreach (var chunk in source)
        {
            var hit = false;
            foreach (var region in regions)
            {
                if (chunk.StartPosition == region.Start && chunk.StartPosition < region.End)
                {
                    hit = true;
                    result.Add(chunk with { Top = region.Top, Left = region.Left });
                    break;
                }
            }
            if (!hit)
            {
                result.Add(chunk);
            }
        }
        return result;
    }
}
