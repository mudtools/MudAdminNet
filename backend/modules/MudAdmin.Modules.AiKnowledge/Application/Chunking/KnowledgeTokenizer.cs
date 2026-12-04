using System.Collections.Concurrent;

using Microsoft.ML.Tokenizers;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// token 计数：优先真实 tokenizer（默认 gpt-4 → cl100k_base），不可用时降级启发式。
/// <para>
/// tokenizer 按模型名单例缓存；创建失败（未知模型 / 数据包缺失）不抛出——记降级而非阻断索引，
/// 与 <c>AiKnowledgeIndexer</c> 的失败收口语义一致（能索引就先索引，token 数退化为估算）。
/// </para>
/// </summary>
internal static class KnowledgeTokenizer
{
    private const string DefaultModel = "gpt-4";
    private static readonly ConcurrentDictionary<string, Tokenizer?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>获取模型对应的 tokenizer；不可用时返回 null。</summary>
    public static Tokenizer? TryGet(string? model)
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

    /// <summary>统计 token 数：真实 tokenizer 优先，否则启发式。</summary>
    public static int Count(string? model, string text)
    {
        var tokenizer = TryGet(model);
        return tokenizer is not null ? tokenizer.CountTokens(text) : Heuristic(text);
    }

    /// <summary>旧启发式：英文/数字每 4 字符计 1 token，其余每字符计 1 token。</summary>
    public static int Heuristic(string text)
        => Math.Max(1, text.Count(char.IsAsciiLetterOrDigit) / 4 + text.Count(c => !char.IsAsciiLetterOrDigit(c)));
}
