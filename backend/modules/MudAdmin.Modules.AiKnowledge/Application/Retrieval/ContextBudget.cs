namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 上下文 token 预算（ContextBudget）：按排名（传入顺序即排名，最佳在前）累计 token，
/// 超过预算的候选整块丢弃（绝不中途截断——半句证据比缺失更危险）。
/// <para>
/// 从尾部整块丢弃且**跳过超长块继续
/// 填充后续较短块**（不因一个超长块提前结束扫描，以免丢掉更高排名的短块）。
/// 必须在 Lost-in-the-Middle 重排**之前**执行，否则丢弃的将是中段块而非最低排名块。
/// 返回与输入等长的布尔数组（true=保留）。
/// </para>
/// </summary>
public static class ContextBudget
{
    /// <summary><paramref name="maxTokens"/> ≤ 0 表示不限制，全部保留。</summary>
    public static bool[] ComputeKeepMask(IReadOnlyList<int> tokenCounts, int maxTokens)
    {
        var keep = new bool[tokenCounts.Count];
        if (maxTokens <= 0)
        {
            Array.Fill(keep, true);
            return keep;
        }

        var keptTokens = 0;
        for (var i = 0; i < tokenCounts.Count; i++)
        {
            var tokens = Math.Max(0, tokenCounts[i]);
            if (keptTokens + tokens > maxTokens)
            {
                continue;
            }

            keep[i] = true;
            keptTokens += tokens;
        }

        return keep;
    }
}
