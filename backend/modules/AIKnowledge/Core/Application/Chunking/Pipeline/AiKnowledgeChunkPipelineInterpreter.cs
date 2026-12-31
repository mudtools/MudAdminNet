using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Chunking;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking.Pipeline;

/// <summary>DSL 解释器执行上下文：正文、结构化片段与父子目标字符数。</summary>
public sealed record ChunkPipelineContext(
    string Text,
    IReadOnlyList<DocumentSection> Sections,
    ChunkingOptions Options,
    IReadOnlyList<SentenceVector>? SentenceVectors,
    long KnowledgeId,
    long DocumentId,
    int ParentChunkTargetChars);

/// <summary>
/// 切块管线 DSL 解释器：纯函数式按序执行白名单算子，不触碰 IO 与全局状态。
/// <para>
/// 源算子（首位）决定首轮成块，变换算子在其上做确定性后处理；出口统一过坐标契约。
/// 语义类源算子缺句向量时显式降级为递归分块并写注记，绝不静默冒充语义切分。
/// </para>
/// </summary>
public static partial class AiKnowledgeChunkPipelineInterpreter
{
    /// <summary>执行 DSL 并返回满足坐标契约的分块；非法输入抛出可读领域异常。</summary>
    public static IReadOnlyList<TextChunk> Execute(ChunkPipelineDsl dsl, ChunkPipelineContext context,
        ILogger? logger = null, ICollection<string>? notes = null)
    {
        ArgumentNullException.ThrowIfNull(dsl);
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(context.Text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var source = dsl.Operators[0];
        var chunks = ExecuteSource(source, context, logger, notes);
        foreach (var op in dsl.Operators.Skip(1))
        {
            chunks = AiKnowledgeChunkPipelineTransforms.Apply(op, chunks, context, notes);
        }

        return Finalize(context.Text, chunks, logger);
    }

    private static IReadOnlyList<TextChunk> ExecuteSource(ChunkPipelineOperator source,
        ChunkPipelineContext context, ILogger? logger, ICollection<string>? notes)
    {
        return source switch
        {
            SplitOperator split => ExecuteSplit(split, context, logger, notes),
            QaParseOperator => ExecuteQaParse(context, notes),
            TitleHierarchyOperator hierarchy => ExecuteTitleHierarchy(hierarchy, context, notes),
            TableRowsPerChunkOperator table => ExecuteTableRows(table, context, notes),
            ParentChildOperator parentChild => ExecuteParentChild(parentChild, context, notes),
            _ => throw new DomainException($"算子 {source.Op} 不能作为源算子")
        };
    }

    private static IReadOnlyList<TextChunk> ExecuteSplit(SplitOperator split, ChunkPipelineContext context,
        ILogger? logger, ICollection<string>? notes)
    {
        switch (split.Mode)
        {
            case "sentence":
                if (context.SentenceVectors is null || context.SentenceVectors.Count == 0)
                {
                    const string fallback =
                        "chunking_fallback=pipeline_sentence_reason：语义分块缺少预计算句向量，已退化为递归字符分块";
                    notes?.Add(fallback);
                    AiKnowledgeMetrics.OnChunkingFallback("pipeline_sentence_reason");
                    if (logger is not null)
                    {
                        Log.PipelineSentenceFallback(logger);
                    }

                    return new RecursiveChunkingStrategy().Chunk(context.Text, context.Options);
                }

                return new SemanticChunkingStrategy(logger).ChunkSections(
                    context.Sections, context.Text, context.Options with { SentenceVectors = context.SentenceVectors });
            case "char":
                // Recursive 不消费结构化片段（坐标本就是全文坐标），走纯文本入口。
                return new RecursiveChunkingStrategy().Chunk(context.Text, context.Options);
            case "paragraph":
                return new RecursiveChunkingStrategy().Chunk(context.Text,
                    context.Options with { Delimiters = ["\n\n", "\n"] });
            case "length":
                return FixedLengthSplit(context.Text, split.Size!.Value);
            default:
                throw new DomainException($"未知的 split 模式：{split.Mode}");
        }
    }

    private static IReadOnlyList<TextChunk> ExecuteQaParse(ChunkPipelineContext context, ICollection<string>? notes)
    {
        // 先看内容能否解析为问答对（不再以文件扩展名作为准入条件），解析不出即显式回落递归分块。
        try
        {
            var parsed = QaChunkParser.Chunk(context.Text);
            if (parsed.SkippedPairs > 0)
            {
                notes?.Add($"问答分块跳过 {parsed.SkippedPairs} 行无效内容");
            }

            return parsed.Chunks;
        }
        catch (DomainException exception)
        {
            notes?.Add(
                $"{ChunkingNoteCodes.QaShapeFallback} 未识别到问答结构，已按递归分块策略处理（{exception.Message}）");
            return new RecursiveChunkingStrategy().Chunk(context.Text, context.Options);
        }
    }

    private static List<TextChunk> ExecuteTitleHierarchy(TitleHierarchyOperator hierarchy,
        ChunkPipelineContext context, ICollection<string>? notes)
    {
        var options = hierarchy.Cap > 0 ? context.Options with { TargetChars = hierarchy.Cap } : context.Options;
        var chunks = new HierarchicalMergerChunkingStrategy()
            .ChunkSections(context.Sections, context.Text, options)
            .Where(chunk => chunk.HeadingLevel is null || chunk.HeadingLevel <= hierarchy.Levels)
            .ToList();

        if (hierarchy.RootAsHeading && context.Sections.Count > 0)
        {
            // 根标题单独成块：仅当存在纯标题区域时有意义，其余情况保持面包屑口径。
            var regions = SectionRegions.Build(context.Sections, context.Text);
            var rootIndex = regions.FindIndex(region => region.IsHeadingOnly);
            if (rootIndex >= 0)
            {
                var root = regions[rootIndex];
                if (!chunks.Any(chunk => chunk.StartPosition == root.Start && chunk.EndPosition == root.End))
                {
                    var body = context.Text[root.Start..root.End];
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        chunks.Insert(0, new TextChunk
                        {
                            Text = body,
                            PrefixText = string.Empty,
                            ChunkIndex = 0,
                            StartPosition = root.Start,
                            EndPosition = root.End,
                            Heading = root.Heading,
                            HeadingLevel = root.HeadingLevel
                        });
                    }
                }
            }
        }

        return chunks;
    }

    private static IReadOnlyList<TextChunk> ExecuteTableRows(TableRowsPerChunkOperator table,
        ChunkPipelineContext context, ICollection<string>? notes)
    {
        var fallback = new RecursiveChunkingStrategy();
        var chunks = TablePresetChunker.TryChunk(context.Sections, context.Text, table.Rows, context.Options, fallback);
        if (chunks is null)
        {
            notes?.Add("表格行粒度源算子未命中表格区域，已回落递归字符分块");
            return fallback.Chunk(context.Text, context.Options);
        }

        return chunks;
    }

    private static List<TextChunk> ExecuteParentChild(ParentChildOperator parentChild,
        ChunkPipelineContext context, ICollection<string>? notes)
    {
        var options = context.Options with
        {
            Delimiters = parentChild.Delims,
            ChildrenDelimiters = parentChild.Delims
        };
        return ParentChildChunker.Chunk(context.Sections, context.Text,
            new RecursiveChunkingStrategy(), options, context.KnowledgeId, context.DocumentId,
            context.ParentChunkTargetChars);
    }

    private static List<TextChunk> FixedLengthSplit(string text, int size)
    {
        var chunks = new List<TextChunk>();
        var index = 0;
        while (index < text.Length)
        {
            var remaining = text.Length - index;
            var length = Math.Min(size, remaining);
            var trimmed = TextSpans.Trim(text, index, index + length);
            if (!trimmed.IsEmpty)
            {
                chunks.Add(new TextChunk
                {
                    Text = text[trimmed.Start..trimmed.End],
                    PrefixText = string.Empty,
                    ChunkIndex = chunks.Count,
                    StartPosition = trimmed.Start,
                    EndPosition = trimmed.End
                });
            }

            index += length;
        }

        if (chunks.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return chunks;
    }

    private static TextChunk[] Finalize(string fullText, IReadOnlyList<TextChunk> chunks,
        ILogger? logger)
    {
        if (chunks.Count == 0)
        {
            throw new DomainException("切块管线没有产出任何分段");
        }

        var ordered = chunks.OrderBy(chunk => chunk.StartPosition).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            ordered[index] = ordered[index] with { ChunkIndex = index };
        }

        // 与人工切块共用同一坐标契约；失败即拒绝本代索引，不允许带病落库。
        ChunkCoordinateContract.Verify(fullText, ordered);
        if (logger is not null)
        {
            Log.PipelineProduced(logger, ordered.Length);
        }

        return ordered;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "切块管线语义源算子缺少句向量，已降级为递归字符分块")]
        public static partial void PipelineSentenceFallback(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "切块管线产出 {Count} 个分段")]
        public static partial void PipelineProduced(ILogger logger, int count);
    }
}
