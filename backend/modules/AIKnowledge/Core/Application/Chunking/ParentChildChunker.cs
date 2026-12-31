using System.Security.Cryptography;
using System.Text;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 父子分块（隐藏父行模型）：父块按 section 边界切并物化为隐藏行，子块在父块内按当前策略再切，共享 ParentKey。
/// 父行 IsVisible=false，不参与召回与向量同步；位置仍为全文坐标，引用回链到命中子块。
/// </summary>
internal static class ParentChildChunker
{
    public static List<TextChunk> Chunk(IReadOnlyList<DocumentSection> sections, string text,
        IChunkingStrategy childStrategy, ChunkingOptions options, long knowledgeId, long documentId,
        int parentTargetChars)
    {
        var parentStrategy = new RecursiveChunkingStrategy();
        var parentOptions = options with
        {
            // 父块必须严格大于<b>生效</b>的子块目标（覆盖后全局 ChunkTargetChars 不再是唯一事实）：
            // 否则知识库把目标字符数调大到超过 ParentChunkTargetChars 时，父块会小于子块，父子语义反转。
            TargetChars = Math.Max(options.TargetChars + 1, parentTargetChars),
            OverlapChars = 0,
            OverlappedPercent = null,
            SentenceVectors = null
        };

        var regions = sections is { Count: > 0 }
            ? SectionRegions.Build(sections, text)
            : new List<SectionRegion> { new(0, text.Length, null, null, null) };

        var result = new List<TextChunk>();
        var parentOrdinal = 0;
        // 纯标题区域只入标题栈：标题行作为紧随其后的父/子块固定前缀，
        // 既不产出"只有标题"的碎片块，也不把标题文字丢掉。
        var pendingHeadings = new List<string>();
        var pendingOnly = new List<SectionRegion>();
        foreach (var region in regions)
        {
            if (region.IsHeadingOnly)
            {
                pendingHeadings.Add(HeadingLineOf(region, text));
                pendingOnly.Add(region);
                continue;
            }

            // 空正文区域不得进递归策略：否则整个文档会被一个空串拖崩。
            if (string.IsNullOrEmpty(text[region.Start..region.End]))
            {
                continue;
            }

            var prefix = pendingHeadings.Count == 0
                ? string.Empty
                : string.Join(" > ", pendingHeadings) + "\n";
            pendingHeadings.Clear();
            pendingOnly.Clear();

            var regionParents = parentStrategy.Chunk(text[region.Start..region.End], parentOptions);
            foreach (var parent in regionParents)
            {
                var parentStart = region.Start + parent.StartPosition;
                var parentEnd = region.Start + parent.EndPosition;
                var parentBody = text[parentStart..parentEnd];
                var childOptions = options with
                {
                    // 子块分隔符独立可配；未配置时沿用父级分隔符表，保持既有行为。
                    Delimiters = options.ChildrenDelimiters ?? options.Delimiters,
                    SentenceVectors = SliceSentenceVectors(options.SentenceVectors, parentStart, parentEnd)
                };
                var children = childStrategy.Chunk(parentBody, childOptions);
                if (children.Count == 0)
                {
                    continue;
                }

                // 父行坐标对齐子块实际并集边界：递归策略会裁剪首尾空白，若父行保留原始区间，
                // 喂给模型的父正文就包含命中子块之外的空白且无法与坐标契约闭合。
                var parentContentStart = parentStart + children.Min(child => child.StartPosition);
                var parentContentEnd = parentStart + children.Max(child => child.EndPosition);
                var parentContent = text[parentContentStart..parentContentEnd];
                var parentKey = CreateParentKey(knowledgeId, documentId, parentOrdinal++, parentBody);
                // 父行占用正常 chunk_no（唯一索引要求），IsVisible=false 使其默认不进候选。
                result.Add(new TextChunk
                {
                    Text = prefix + parentContent,
                    PrefixText = prefix,
                    ChunkIndex = result.Count,
                    StartPosition = parentContentStart,
                    EndPosition = parentContentEnd,
                    Heading = region.Heading,
                    HeadingLevel = region.HeadingLevel,
                    Page = region.Page,
                    ParentKey = parentKey,
                    IsVisible = false,
                    SemanticDescription = region.SemanticDescription,
                    RegionLabel = region.RegionLabel,
                    ContentKind = MudAdmin.Modules.AiKnowledge.Domain.ChunkContentKind.HiddenParent
                });
                foreach (var child in children)
                {
                    result.Add(child with
                    {
                        // 可见子块同样带面包屑前缀：父行不参与召回，前缀只加在父行等于白花成本。
                        Text = prefix + child.Text,
                        PrefixText = prefix + child.PrefixText,
                        ChunkIndex = result.Count,
                        StartPosition = parentStart + child.StartPosition,
                        EndPosition = parentStart + child.EndPosition,
                        Heading = region.Heading,
                        HeadingLevel = region.HeadingLevel,
                        Page = region.Page,
                        ParentKey = parentKey,
                        IsVisible = true,
                        SemanticDescription = region.SemanticDescription ?? child.SemanticDescription,
                        RegionLabel = region.RegionLabel ?? child.RegionLabel
                    });
                }
            }
        }

        // 尾随标题（文档以标题结尾，或全篇只有标题）：各自成块，内容不丢
        foreach (var region in pendingOnly)
        {
            result.Add(new TextChunk
            {
                Text = text[region.Start..region.End],
                PrefixText = string.Empty,
                ChunkIndex = result.Count,
                StartPosition = region.Start,
                EndPosition = region.End,
                Heading = region.Heading,
                HeadingLevel = region.HeadingLevel,
                Page = region.Page,
                IsVisible = true
            });
        }

        if (result.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return result;
    }

    /// <summary>标题区域的实际文字：优先用 <see cref="SectionRegion.Heading"/>，缺失时取区间原文首行。</summary>
    private static string HeadingLineOf(SectionRegion region, string text)
    {
        if (!string.IsNullOrWhiteSpace(region.Heading))
        {
            return region.Heading!.Trim();
        }
        var raw = text[region.Start..region.End].Trim();
        var newline = raw.IndexOf('\n');
        return newline < 0 ? raw : raw[..newline].Trim();
    }

    /// <summary>
    /// 父块键：SHA-256(knowledgeId\0documentId\0父块序号\0父块正文) 截断 16 位十六进制；序号参与哈希以避免同文档同正文父块被合并。
    /// </summary>
    internal static string CreateParentKey(long knowledgeId, long documentId, int parentOrdinal, string parentBody)
    {
        var raw = $"{knowledgeId}\0{documentId}\0{parentOrdinal}\0{parentBody}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    /// <summary>把全文句向量裁到父块区间内并平移为父块局部坐标（父子 + 语义叠加时使用）。</summary>
    private static SentenceVector[]? SliceSentenceVectors(IReadOnlyList<SentenceVector>? sentenceVectors,
        int start, int end)
    {
        if (sentenceVectors is null || sentenceVectors.Count == 0)
        {
            return null;
        }

        var sliced = sentenceVectors
            .Where(item => item.Span.Start >= start && item.Span.End <= end)
            .Select(item => new SentenceVector(
                new SentenceSpan(item.Span.Text, item.Span.Start - start, item.Span.End - start), item.Vector))
            .ToArray();
        return sliced.Length == 0 ? null : sliced;
    }
}
