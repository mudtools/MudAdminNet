using System.Text.RegularExpressions;

namespace MudAdmin.AI;

/// <summary>问答文本共用的编号前缀模式，供召回分块与问题推荐保持一致。</summary>
internal static partial class QuestionTextPatterns
{
    [GeneratedRegex(@"^\d+[\.、:：\)]\s*", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    public static partial Regex NumberPrefix();
}