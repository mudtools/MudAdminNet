using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 标题树合并分块（Hierarchical）：按 <see cref="DocumentSection"/> 的标题层级维护标题栈，
/// 生成"祖先标题面包屑 + 正文"的块，使章节不被拦腰切断、块自带层级上下文。
/// <para>
/// <para>
/// 面包屑写入 <see cref="TextChunk.PrefixText"/> 而非拼进正文坐标：<see cref="TextChunk.Text"/> 仍是
/// 完整喂养文本（面包屑 + 正文），但 <c>[StartPosition, EndPosition)</c> 只覆盖正文，引用高亮不再错位。
/// </para>
/// </summary>
public sealed class HierarchicalMergerChunkingStrategy : IChunkingStrategy
{
    public string Name => "Hierarchical";

    /// <summary>无 sections 场景的兜底：等同递归分块。</summary>
    public IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions options)
        => new RecursiveChunkingStrategy().Chunk(text, options);

    /// <summary>按标题树成块。<paramref name="fullText"/> 为各 section.Text 以换行拼接的全文。</summary>
    public IReadOnlyList<TextChunk> ChunkSections(IReadOnlyList<DocumentSection> sections, string fullText,
        ChunkingOptions options)
    {
        if (string.IsNullOrEmpty(fullText))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        if (sections is null || sections.Count == 0)
        {
            return Chunk(fullText, options);
        }

        var recursive = new RecursiveChunkingStrategy();
        var result = new List<TextChunk>();
        var stack = new List<(int Level, string Heading)>();

        foreach (var region in SectionRegions.Build(sections, fullText))
        {
            if (region.HeadingLevel is { } level && !string.IsNullOrWhiteSpace(region.Heading))
            {
                while (stack.Count > 0 && stack[^1].Level >= level)
                {
                    stack.RemoveAt(stack.Count - 1);
                }
                stack.Add((level, region.Heading!));
            }

            // 纯标题区域只入栈不成块（R12）：标题已是后续块的面包屑前缀，
            // 再产出一个"只有标题"的块只会稀释召回并抬高 embedding 成本。
            if (region.IsHeadingOnly)
            {
                continue;
            }

            // 空正文的区域片段：没有可切分文字，
            // 由 <see cref="KnowledgeChunker"/> 在描述可用时物化为语义占位块；此处不得把空串喂给递归策略。
            if (string.IsNullOrEmpty(fullText[region.Start..region.End]))
            {
                continue;
            }

            var breadcrumb = string.Join(" > ", stack.Select(entry => entry.Heading));

            // 段内再切分时为目标字符扣除面包屑占位，避免加前缀后整体超限。
            var innerTarget = Math.Max(50, options.TargetChars - (breadcrumb.Length == 0 ? 0 : breadcrumb.Length + 1));
            var subOptions = options with { TargetChars = innerTarget };
            foreach (var sub in recursive.Chunk(fullText[region.Start..region.End], subOptions))
            {
                var start = region.Start + sub.StartPosition;
                var end = region.Start + sub.EndPosition;
                var prefix = breadcrumb.Length == 0 ? sub.PrefixText : breadcrumb + "\n" + sub.PrefixText;
                result.Add(new TextChunk
                {
                    Text = prefix + fullText[start..end],
                    PrefixText = prefix,
                    ChunkIndex = result.Count,
                    StartPosition = start,
                    EndPosition = end,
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
            // 全篇只有标题行（目录页/大纲页）：跳过成块后不能就此判定"无可索引文本"，
            // 回退递归分块保住内容（宁可块少也不让整篇索引失败）。
            return Chunk(fullText, options);
        }

        return result;
    }
}
