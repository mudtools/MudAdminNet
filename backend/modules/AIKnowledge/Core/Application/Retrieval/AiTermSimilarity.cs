using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 词项相似度（两段融合第二段的 tsim）：查询词项对块内容的重合度，
/// 字段权重 content×1、title×2、important_kwd×5、question_tks×6。
/// <para>
/// 每个查询词取其在各字段中命中的最高权重，累加后按「词数 × 最高字段权重」归一化到 0..1；
/// 归一化口径固定，不随查询长度或字段组合漂移，才能与向量分同量纲相加。
/// </para>
/// <para>
/// 只负责 tsim：现有关键词通道 <see cref="AiKnowledgeKeywordSearch.Rank"/> 的分数保持独立，
/// 两者不得互相替代或混用。
/// </para>
/// </summary>
public static class AiTermSimilarity
{
    /// <summary>正文字段权重。</summary>
    public const double ContentWeight = 1d;

    /// <summary>标题字段权重。</summary>
    public const double TitleWeight = 2d;

    /// <summary>重要关键词字段权重。</summary>
    public const double ImportantKeywordWeight = 5d;

    /// <summary>问题字段权重。</summary>
    public const double QuestionWeight = 6d;

    /// <summary>计算一个候选块的词项相似度，返回 0..1；无查询词时为 0。</summary>
    public static double Score(AiKnowledgeCitationRow row, IReadOnlyList<string> queryTokens)
    {
        if (queryTokens.Count == 0)
        {
            return 0d;
        }
        var content = row.Content;
        var title = row.Title ?? row.Heading;
        var importantKeyword = row.ImportantKeyword ?? row.Keywords;
        var questions = row.Questions;
        var total = 0d;
        foreach (var token in queryTokens)
        {
            if (token.Length == 0)
            {
                continue;
            }
            var hit = 0d;
            if (ContainsToken(content, token))
            {
                hit = ContentWeight;
            }
            if (ContainsToken(title, token))
            {
                hit = Math.Max(hit, TitleWeight);
            }
            if (ContainsToken(importantKeyword, token))
            {
                hit = Math.Max(hit, ImportantKeywordWeight);
            }
            if (ContainsToken(questions, token))
            {
                hit = Math.Max(hit, QuestionWeight);
            }
            total += hit;
        }
        return Math.Clamp(total / (QuestionWeight * queryTokens.Count), 0d, 1d);
    }

    private static bool ContainsToken(string? field, string token)
        => !string.IsNullOrEmpty(field)
           && field.Contains(token, StringComparison.OrdinalIgnoreCase);
}
