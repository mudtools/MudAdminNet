using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 标题树合并分块（Hierarchical）：按 <see cref="DocumentSection"/> 的标题层级维护标题栈，
/// 生成“祖先标题面包屑 + 正文”的块，使章节不被拦腰切断、块自带层级上下文。
/// <para>
/// 移植参考 RAG.NET <c>HierarchicalMergerChunkingStrategy</c> 的标题栈思路；本实现复用
/// <see cref="RecursiveChunkingStrategy"/> 做段内再切分，并保持块位置为**全文坐标**（用于引用回链）。
/// </para>
/// </summary>
public sealed class HierarchicalMergerChunkingStrategy : IChunkingStrategy
{
    public string Name => "Hierarchical";

    /// <summary>无 sections 场景的兜底：等同递归分块。</summary>
    public IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions options)
        => new RecursiveChunkingStrategy().Chunk(text, options);

    /// <summary>按标题树成块。<paramref name="fullText"/> 为各 section.Text 以换行拼接的全文。</summary>
    public static IReadOnlyList<TextChunk> ChunkSections(IReadOnlyList<DocumentSection> sections, string fullText,
        ChunkingOptions options)
    {
        if (sections is null || sections.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var recursive = new RecursiveChunkingStrategy();
        var result = new List<TextChunk>();
        var stack = new List<(int Level, string Heading)>();
        var chunkIndex = 0;
        var cursor = 0;

        foreach (var section in sections)
        {
            if (section.HeadingLevel is { } level && !string.IsNullOrWhiteSpace(section.Heading))
            {
                while (stack.Count > 0 && stack[^1].Level >= level)
                {
                    stack.RemoveAt(stack.Count - 1);
                }
                stack.Add((level, section.Heading!));
            }

            var breadcrumb = string.Join(" > ", stack.Select(entry => entry.Heading));
            var sectionStart = FindStart(fullText, section.Text, cursor);

            // 段内再切分时为目标字符扣除面包屑占位，避免加前缀后整体超限。
            var innerTarget = Math.Max(50, options.TargetChars - (breadcrumb.Length == 0 ? 0 : breadcrumb.Length + 1));
            var subOptions = options with { TargetChars = innerTarget };
            foreach (var sub in recursive.Chunk(section.Text, subOptions))
            {
                var text = breadcrumb.Length == 0 ? sub.Text : breadcrumb + "\n" + sub.Text;
                result.Add(new TextChunk
                {
                    Text = text,
                    ChunkIndex = chunkIndex++,
                    StartPosition = sectionStart + sub.StartPosition,
                    EndPosition = sectionStart + sub.EndPosition,
                    Heading = section.Heading,
                    Page = section.Page
                });
            }

            cursor = sectionStart + section.Text.Length;
        }

        if (result.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }
        return result;
    }

    private static int FindStart(string fullText, string sectionText, int cursor)
    {
        var index = fullText.IndexOf(sectionText, cursor, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidOperationException("结构化片段在原文中未找到，段落坐标不一致");
        }
        return index;
    }
}
