using MudAdmin.Api.Contracts.Documents;

using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 切块收尾：区域语义回填、坐标契约自检、整篇成块，以及来源种类与管线版本标记。
/// 门面只负责编排，这些纯变换统一在此收口，避免编排逻辑与坐标细节互相挤占。
/// </summary>
internal static class KnowledgeChunkPostProcessor
{
    /// <summary>区域语义应用 + 坐标回填 + 可选坐标契约自检。</summary>
    public static IReadOnlyList<TextChunk> Finalize(ChunkRequest request, IReadOnlyList<TextChunk> source,
        bool coordinateStrict)
    {
        var filled = ChunkCoordinateFiller.Fill(request.Sections, request.Text,
            RegionSemanticApplier.Apply(request.Sections, request.Text, source));
        if (coordinateStrict)
        {
            ChunkCoordinateContract.Verify(request.Text, filled);
        }

        return filled;
    }

    /// <summary>整篇成块（one 预设与全文短路共用）：不再额外物化父行，避免父子模型下父块与子块重合重复正文。</summary>
    public static TextChunk WholeDocumentChunk(string text)
    {
        var trimmed = TextSpans.Trim(text, 0, text.Length);
        var body = text[trimmed.Start..trimmed.End];
        return new TextChunk
        {
            Text = body,
            PrefixText = string.Empty,
            ChunkIndex = 0,
            StartPosition = trimmed.Start,
            EndPosition = trimmed.End
        };
    }

    /// <summary>标记分块来源与生效管线版本；已带来源的块不被覆盖。</summary>
    public static TextChunk[] Stamp(IReadOnlyList<TextChunk> chunks, string sourceKind, long? pipelineVersionId)
        => chunks.Select(chunk => chunk with
        {
            SourceKind = string.IsNullOrEmpty(chunk.SourceKind) ? sourceKind : chunk.SourceKind,
            PipelineVersionId = pipelineVersionId
        }).ToArray();
}
