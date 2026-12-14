using System.Collections.Concurrent;

using Microsoft.ML.Tokenizers;

namespace MudAdmin.Infrastructure.Abstractions.Text;

/// <summary>
/// token 计数唯一实现（AI 用量估算与知识分块共用）：优先真实 tokenizer（默认 gpt-4 → cl100k_base），
/// 不可用时退化为启发式（ASCII 字母/数字每 4 字符 1 token，其余每字符 1 token）。
/// <para>
/// 放在 Abstractions 是因为模块不得引用适配器：AI 适配器与 AIKnowledge 模块都需要同一口径，
/// 复制两份会让"用量"和"裁剪"随任一侧改公式而漂移。创建失败（未知模型/数据包缺失）不抛出，只降级。
/// </para>
/// </summary>
public static class TokenCounter
{
    private const string DefaultModel = "gpt-4";

    private static readonly ConcurrentDictionary<string, Tokenizer?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>统计 token 数（空文本返回 0）。</summary>
    public static int Count(string? model, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var tokenizer = TryGet(model);
        return tokenizer is not null ? tokenizer.CountTokens(text) : Heuristic(text);
    }

    /// <summary>启发式估算：英文/数字每 4 字符计 1 token，其余每字符计 1 token。</summary>
    public static int Heuristic(string text)
        => Math.Max(1, text.Count(char.IsAsciiLetterOrDigit) / 4 + text.Count(c => !char.IsAsciiLetterOrDigit(c)));

    /// <summary>
    /// 返回每个 token 在原文中的字符偏移（byte-level BPE 可能把多字节字符拆到多个 token，只能按偏移切原文）；
    /// tokenizer 不可用或文本为空时返回 null，由调用方决定降级策略。
    /// </summary>
    public static IReadOnlyList<(int Start, int End)>? TryGetTokenOffsets(string? model, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var tokenizer = TryGet(model);
        if (tokenizer is null)
        {
            return null;
        }

        var tokens = tokenizer.EncodeToTokens(text, out _);
        var offsets = new (int Start, int End)[tokens.Count];
        for (var i = 0; i < tokens.Count; i++)
        {
            offsets[i] = (tokens[i].Offset.Start.Value, tokens[i].Offset.End.Value);
        }

        return offsets;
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
}
