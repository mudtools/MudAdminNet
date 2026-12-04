using System.Runtime.InteropServices;

using Microsoft.ML.Tokenizers;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 基于 token 字符偏移的窗口切片（在原文上取子串，绝不解码 token 窗口）。
/// <para>
/// byte-level BPE（cl100k）可能把一个多字节字符拆到多个 token，解码窗口会产出 U+FFFD 替换符，
/// 既污染文本又漂移区间；因此只取 token 的字符偏移再切原文。移植自 RAG.NET
/// <c>TokenWindowSplitter</c>，改为按传入 tokenizer 计算。
/// </para>
/// </summary>
internal static class TokenWindowSplitter
{
    /// <summary>一个 token 窗口：闭区间 token 序号 + 文本内字符区间。</summary>
    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct TokenWindow(int FirstToken, int LastToken, int Start, int End);

    /// <summary>用 tokenizer 计算文本的 token 偏移并窗口化。</summary>
    public static List<TokenWindow> Split(Tokenizer tokenizer, string text, int windowTokens, int overlapTokens)
    {
        var tokens = tokenizer.EncodeToTokens(text, out _);
        var offsets = new (int Start, int End)[tokens.Count];
        for (var i = 0; i < tokens.Count; i++)
        {
            offsets[i] = (tokens[i].Offset.Start.Value, tokens[i].Offset.End.Value);
        }

        return Split(offsets, text.Length, windowTokens, overlapTokens);
    }

    /// <summary>以步长 <c>windowTokens - overlapTokens</c> 窗口化 token 偏移。</summary>
    public static List<TokenWindow> Split(
        IReadOnlyList<(int Start, int End)> tokenOffsets,
        int textLength,
        int windowTokens,
        int overlapTokens)
    {
        var windows = new List<TokenWindow>();
        var step = windowTokens - overlapTokens;
        var coveredEnd = 0;
        for (var first = 0; first < tokenOffsets.Count; first += step)
        {
            var last = Math.Min(first + windowTokens, tokenOffsets.Count) - 1;
            var isFinal = last == tokenOffsets.Count - 1;

            int start, end;
            if (overlapTokens == 0)
            {
                // 分区模式：连续、非递减；末窗强制收口到文本末尾。
                start = coveredEnd;
                end = isFinal ? textLength : Math.Max(tokenOffsets[last].End, coveredEnd);
            }
            else
            {
                // 重叠模式：各窗用自己的 token 区间，相邻窗口有意重叠。
                start = tokenOffsets[first].Start;
                end = Math.Max(tokenOffsets[last].End, start);
            }

            // 跳过零字符推进的窗口（例如整窗落在单个多字节字符内部）。
            if (end > coveredEnd)
            {
                windows.Add(new TokenWindow(first, last, start, end));
                coveredEnd = end;
            }

            if (isFinal)
            {
                break;
            }
        }

        return windows;
    }
}
