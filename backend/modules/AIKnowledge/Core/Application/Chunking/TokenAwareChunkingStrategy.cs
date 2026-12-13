using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// Token 感知分块：用真实 tokenizer 的 token 字符偏移在原文上窗口化，防止块超过 embedding 模型
/// token 上限。tokenizer 不可用时回退到 <see cref="RecursiveChunkingStrategy"/>。
/// </summary>
public sealed class TokenAwareChunkingStrategy : IChunkingStrategy
{
    public string Name => "TokenAware";

    public IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions options)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw new DomainException("文档未包含可索引文本");
        }

        var offsets = TokenCounter.TryGetTokenOffsets(options.TokenizerModel, text);
        if (offsets is null)
        {
            // tokenizer 不可用：退化为递归字符分块，保证索引可持续。
            return new RecursiveChunkingStrategy().Chunk(text, options);
        }

        var window = Math.Max(1, options.TargetTokens);
        var overlap = Math.Clamp(options.OverlapTokens, 0, window - 1);

        var windows = TokenWindowSplitter.Split(offsets, text.Length, window, overlap);
        var chunks = new List<TextChunk>(windows.Count);
        foreach (var win in windows)
        {
            // 窗口区间按空白收紧到正文，坐标与 Text 严格对齐（不变量 1）。
            var span = TextSpans.Trim(text, win.Start, win.End);
            if (span.IsEmpty)
            {
                continue;
            }

            chunks.Add(new TextChunk
            {
                Text = text[span.Start..span.End],
                ChunkIndex = chunks.Count,
                StartPosition = span.Start,
                EndPosition = span.End
            });
        }

        if (chunks.Count == 0)
        {
            throw new DomainException("文档未包含可索引文本");
        }

        return chunks;
    }
}
