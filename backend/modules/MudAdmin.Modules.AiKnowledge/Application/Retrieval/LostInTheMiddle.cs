namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// Lost-in-the-Middle 重排：把已按相关度降序排列的候选重排为“首尾高相关、中间低相关”，
/// 以缓解长上下文中间内容被模型忽略的问题（Liu et al. 2023）。
/// </summary>
public static class LostInTheMiddle
{
    /// <summary>重排；少于等于 2 项时顺序不变。</summary>
    public static IReadOnlyList<T> Reorder<T>(IReadOnlyList<T> ordered)
    {
        if (ordered.Count <= 2)
        {
            return ordered.ToArray();
        }

        var reordered = new T[ordered.Count];
        var left = 0;
        var right = ordered.Count - 1;
        for (var i = 0; i < ordered.Count; i++)
        {
            if (i % 2 == 0)
            {
                reordered[left++] = ordered[i];
            }
            else
            {
                reordered[right--] = ordered[i];
            }
        }

        return reordered;
    }
}
