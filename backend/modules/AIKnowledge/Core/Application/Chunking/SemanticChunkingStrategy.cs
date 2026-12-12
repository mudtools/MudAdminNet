using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 语义分块策略（Semantic）：<see cref="IChunkingStrategy"/> 的正式实现。
/// <para>
/// 句向量由索引器预计算后经 <see cref="ChunkingOptions.SentenceVectors"/> 传入；缺省时退化为递归分块
/// 并记 Warning（<b>不静默</b>——分段查看与召回调试需要知道当前并非语义切分）。
/// </para>
/// <para>
/// 结构化元数据：<see cref="ChunkingOptions.CrossSectionBreak"/> 为 true 时按 section 边界分区，
/// 每个分区独立分组并回填 <see cref="TextChunk.Heading"/>/<see cref="TextChunk.Page"/>，
/// 避免跨章节合并导致的元数据丢失。
/// </para>
/// </summary>
public sealed partial class SemanticChunkingStrategy(ILogger? logger = null)
    : IChunkingStrategy
{
    public string Name => "Semantic";

    public bool RequiresSentenceEmbeddings => true;

    public IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions options) => ChunkSections([], text, options);

    public IReadOnlyList<TextChunk> ChunkSections(IReadOnlyList<DocumentSection> sections, string fullText,
        ChunkingOptions options)
    {
        if (string.IsNullOrEmpty(fullText))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var sentenceVectors = options.SentenceVectors;
        if (sentenceVectors is null || sentenceVectors.Count == 0)
        {
            if (logger is not null)
            {
                Log.SentenceVectorsMissing(logger);
            }

            return new RecursiveChunkingStrategy().Chunk(fullText, options);
        }

        var sentences = sentenceVectors.Select(item => item.Span).ToArray();
        var embeddings = sentenceVectors.Select(item => item.Vector).ToArray();
        var regions = sections is { Count: > 0 } && options.CrossSectionBreak
            ? SectionRegions.Build(sections, fullText)
            : [];

        var result = new List<TextChunk>();
        foreach (var region in regions)
        {
            var regionSentences = new List<SentenceSpan>();
            var regionEmbeddings = new List<ReadOnlyMemory<float>>();
            for (var index = 0; index < sentences.Length; index++)
            {
                if (sentences[index].Start >= region.Start && sentences[index].Start < region.End)
                {
                    regionSentences.Add(sentences[index]);
                    regionEmbeddings.Add(embeddings[index]);
                }
            }

            foreach (var chunk in SemanticChunker.Group(fullText, regionSentences, regionEmbeddings,
                         options.TargetChars, options.BreakpointPercentile))
            {
                result.Add(chunk with
                {
                    ChunkIndex = result.Count,
                    Heading = region.Heading,
                    Page = region.Page,
                    SemanticDescription = region.SemanticDescription,
                    RegionLabel = region.RegionLabel
                });
            }
        }

        // 没有任何句子落在 section 区间内（结构化片段与句子切分不一致）时退化为全文分组，避免丢块。
        if (result.Count == 0)
        {
            result.AddRange(SemanticChunker.Group(fullText, sentences, embeddings, options.TargetChars,
                options.BreakpointPercentile));
        }

        if (result.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return result;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "语义分块缺少预计算句向量，本次已退化为递归字符分块（结果不等价于语义切分）")]
        public static partial void SentenceVectorsMissing(ILogger logger);
    }
}
