using System.Text.RegularExpressions;

namespace MudAdmin.AI.Serialization;

/// <summary>
/// AI 回复 JSON 对象提取（唯一实现）：去掉代码围栏后，从第一个 <c>{</c> 起按括号配对（跳过字符串与转义）
/// 取第一个完整对象，兼容前后说明文字与截断输出。
/// 元数据抽取与工作流表单 Schema 生成共用，避免两份括号扫描对截断/嵌套的处理分叉。
/// </summary>
internal static partial class AiJsonReplyExtractor
{
    /// <summary>提取第一个完整 JSON 对象；没有对象或括号不闭合时返回 null。</summary>
    public static string? Extract(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var text = CodeFencePattern().Replace(content, string.Empty).Trim();
        var start = text.IndexOf('{');
        if (start < 0)
        {
            return null;
        }

        var depth = 0;
        var inString = false;
        var escaped = false;
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (ch == '\\')
                {
                    escaped = true;
                }
                else if (ch == '"')
                {
                    inString = false;
                }
                continue;
            }

            switch (ch)
            {
                case '"':
                    inString = true;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    if (depth == 0)
                    {
                        return text[start..(i + 1)];
                    }
                    break;
            }
        }
        return null;
    }

    [GeneratedRegex("```[a-zA-Z]*|```", RegexOptions.Compiled)]
    private static partial Regex CodeFencePattern();
}
