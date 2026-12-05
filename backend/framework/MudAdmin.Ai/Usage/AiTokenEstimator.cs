using System.Collections.Concurrent;

using Microsoft.ML.Tokenizers;

namespace MudAdmin.Ai.Usage;

/// <summary>
/// 上下文用量估算：优先真实 tokenizer（按 <c>Ai:Rag:ChunkTokenizerModel</c>），
/// 不可用时退化为启发式（ASCII 字母/数字每 4 字符 1 token，其余每字符 1 token）。
/// 与知识分块使用同一模型名，保证"用量"和"裁剪"口径一致。
/// </summary>
internal static class AiTokenEstimator
{
    private const string DefaultModel = "gpt-4";
    private static readonly ConcurrentDictionary<string, Tokenizer?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>统计 token 数（空文本返回 0）</summary>
    public static int Count(string? model, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var tokenizer = TryGet(model);
        return tokenizer is not null ? tokenizer.CountTokens(text) : Heuristic(text);
    }

    private static Tokenizer? TryGet(string? model)
    {
        var key = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
        return Cache.GetOrAdd(key, static name =>
        {
            try
            {
                return TiktokenTokenizer.CreateForModel(name);
            }
            catch
            {
                return null;
            }
        });
    }

    private static int Heuristic(string text)
        => Math.Max(1, text.Count(char.IsAsciiLetterOrDigit) / 4 + text.Count(c => !char.IsAsciiLetterOrDigit(c)));
}
