namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>分块策略调参（字符模式与 token 模式并存，按策略取用）。</summary>
public sealed record ChunkingOptions
{
    /// <summary>字符模式单块目标上限。</summary>
    public int TargetChars { get; init; } = 500;

    /// <summary>字符模式相邻块重叠字符数。</summary>
    public int OverlapChars { get; init; } = 80;

    /// <summary>token 模式单块目标上限。</summary>
    public int TargetTokens { get; init; } = 400;

    /// <summary>token 模式相邻块重叠 token 数。</summary>
    public int OverlapTokens { get; init; } = 60;

    /// <summary>
    /// 递归回退分隔符表（段落→换行→句号→空格……）；<c>null</c> 或空表示用策略内置默认表。
    /// 多字符与跨 rune 分隔符均按原样匹配。
    /// </summary>
    public IReadOnlyList<string>? Delimiters { get; init; }

    /// <summary>
    /// 重叠百分比（0~50），按目标上限换算并同时作用于字符/token 域；
    /// <c>null</c> 表示沿用固定 <see cref="OverlapChars"/>/<see cref="OverlapTokens"/>。
    /// </summary>
    public double? OverlappedPercent { get; init; }

    /// <summary>父子模式的子块分隔符表；<c>null</c> 时沿用 <see cref="Delimiters"/>。</summary>
    public IReadOnlyList<string>? ChildrenDelimiters { get; init; }

    /// <summary>表格块额外携带的前置上下文字符数（0 不携带）。</summary>
    public int TableContextSize { get; init; }

    /// <summary>图片页块额外携带的相邻上下文字符数（0 不携带）。</summary>
    public int ImageContextSize { get; init; }

    /// <summary>tokenizer 模型名（决定编码表）。</summary>
    public string TokenizerModel { get; init; } = "gpt-4";

    /// <summary>语义分块断点分位（0~1）：相邻句相似度低于该分位处切块；越小块越大。</summary>
    public double BreakpointPercentile { get; init; } = 0.25;

    /// <summary>语义分块是否强制在 section 边界断块（避免跨章节合并）。</summary>
    public bool CrossSectionBreak { get; init; } = true;

    /// <summary>
    /// 语义分块所需的预计算句向量（区间为全文坐标）；缺省时语义策略退化为递归分块并记 Warning。
    /// <para>由索引器先算句向量再回传，避免策略内部依赖 embedding 客户端。</para>
    /// </summary>
    public IReadOnlyList<SentenceVector>? SentenceVectors { get; init; }

    /// <summary>生效的字符重叠数：百分比优先于固定值（0~50 之外按固定值处理）。</summary>
    public int ResolveOverlapChars()
    {
        var target = Math.Max(1, TargetChars);
        if (OverlappedPercent is >= 0 and <= 50)
        {
            return Math.Clamp((int)Math.Round(target * OverlappedPercent.Value / 100d), 0, target - 1);
        }
        return Math.Clamp(OverlapChars, 0, target - 1);
    }

    /// <summary>生效的 token 重叠数：百分比优先于固定值（0~50 之外按固定值处理）。</summary>
    public int ResolveOverlapTokens()
    {
        var target = Math.Max(1, TargetTokens);
        if (OverlappedPercent is >= 0 and <= 50)
        {
            return Math.Clamp((int)Math.Round(target * OverlappedPercent.Value / 100d), 0, target - 1);
        }
        return Math.Clamp(OverlapTokens, 0, target - 1);
    }

    /// <summary>生效的分隔符表：显式配置优先，缺省回落到递归策略内置表。</summary>
    public IReadOnlyList<string> ResolveDelimiters(IReadOnlyList<string>? defaultDelimiters)
    {
        if (Delimiters is { Count: > 0 })
        {
            var configured = Delimiters.Where(item => !string.IsNullOrEmpty(item)).ToArray();
            if (configured.Length > 0)
            {
                return configured;
            }
        }
        return defaultDelimiters ?? [];
    }
}
