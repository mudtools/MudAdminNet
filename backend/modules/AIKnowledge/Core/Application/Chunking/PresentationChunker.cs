using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 演示/画册预设：每个片段（页）一块，超目标时递归护栏页内切分，位置保持全文坐标。
/// 单页超 PageChunkSoftLimit 记 Warning 并写文档级注记，仍照常索引。
/// </summary>
internal static partial class PresentationChunker
{
    public static List<TextChunk> Chunk(IReadOnlyList<DocumentSection> sections, string text,
        ChunkingOptions options, ICollection<string>? notes, int softLimit, ILogger? logger)
    {
        var regions = sections is { Count: > 0 }
            ? SectionRegions.Build(sections, text)
            : [new SectionRegion(0, text.Length, null, null, null)];
        var oversizedLabels = new List<string>();
        var recursive = new RecursiveChunkingStrategy();
        var result = new List<TextChunk>();
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            var body = text[region.Start..region.End];
            if (string.IsNullOrWhiteSpace(body))
            {
                // 图片页上下文：纯图区域本身没有可索引正文，按配置携带相邻正文作为前缀，
                // 让以图为主的页面也能被召回（默认 0 不改变既有跳过行为）。
                // 已有视觉描述的区域交给出口的区域语义占位块（关键词通道），不再叠一块零长分段，
                // 否则同一坐标会出现两块、召回时互为噪声。
                if (options.ImageContextSize > 0 && region.Kind == DocumentSectionKind.Figure
                    && string.IsNullOrWhiteSpace(region.SemanticDescription))
                {
                    var context = PrecedingText.Resolve(text, region.Start, options.ImageContextSize);
                    if (context.Length > 0)
                    {
                        result.Add(new TextChunk
                        {
                            Text = context,
                            PrefixText = context,
                            ChunkIndex = result.Count,
                            StartPosition = region.Start,
                            EndPosition = region.Start,
                            Heading = region.Heading,
                            HeadingLevel = region.HeadingLevel,
                            Page = region.Page,
                            SemanticDescription = region.SemanticDescription,
                            RegionLabel = region.RegionLabel,
                            ContentKind = MudAdmin.Modules.AiKnowledge.Domain.ChunkContentKind.Placeholder
                        });
                    }
                }

                continue;
            }

            if (softLimit > 0 && body.Length > softLimit)
            {
                var label = region.Page is { } page ? $"第 {page} 页" : $"第 {index + 1} 段";
                oversizedLabels.Add(label);
                if (logger is not null)
                {
                    Log.OversizedPage(logger, label, body.Length, softLimit);
                }
            }

            var regionOptions = options with { OverlapChars = 0, OverlappedPercent = null };
            foreach (var chunk in recursive.Chunk(body, regionOptions))
            {
                result.Add(chunk with
                {
                    ChunkIndex = result.Count,
                    StartPosition = region.Start + chunk.StartPosition,
                    EndPosition = region.Start + chunk.EndPosition,
                    Heading = region.Heading,
                    HeadingLevel = region.HeadingLevel,
                    Page = region.Page,
                    SemanticDescription = region.SemanticDescription,
                    RegionLabel = region.RegionLabel
                });
            }
        }

        if (result.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        if (oversizedLabels.Count > 0)
        {
            notes?.Add($"演示预设存在超大页（{string.Join("、", oversizedLabels)}内容超过单页软上限 " +
                       $"{softLimit} 字符），已按分块目标拆分，建议检查版式或拆分页面");
        }

        return result;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "演示预设单页内容过大：{PageLabel} {Chars} 字符，超过单页软上限 {SoftLimit}，已按分块目标拆分")]
        public static partial void OversizedPage(ILogger logger, string pageLabel, int chars, int softLimit);
    }
}
