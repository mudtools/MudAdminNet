using System.Text;

using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 重排送排文本的术语加权：<c>content + title×2 + importantKeyword×5 + question×6</c>。
/// <para>
/// 交叉编码器按词面重叠打分，对标题/关键词/生成问题这类短而强的信号天然低估；
/// 把权重直接体现在送排文本里。重复只作用于注记字段，
/// 正文仍只出现一次，避免把预算浪费在复制正文上。
/// </para>
/// <para>只在启用重排时生效；未配置字段直接跳过，不影响原文送排。</para>
/// </summary>
public static class AiRerankTermWeighting
{
    public const int TitleRepeat = 2;
    public const int KeywordRepeat = 5;
    public const int QuestionRepeat = 6;

    public static string Build(AiKnowledgeCitationRow row)
    {
        var builder = new StringBuilder(row.Content);
        // Title / ImportantKeyword 为引用行专用加权位；旧调用方未回填时回退到 Heading / Keywords。
        Append(builder, row.Title ?? row.Heading, TitleRepeat);
        Append(builder, row.ImportantKeyword ?? row.Keywords, KeywordRepeat);
        Append(builder, row.Questions, QuestionRepeat);
        return builder.ToString();
    }

    private static void Append(StringBuilder builder, string? text, int repeat)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        var value = text.Trim();
        for (var i = 0; i < repeat; i++)
        {
            builder.Append('\n').Append(value);
        }
    }
}
