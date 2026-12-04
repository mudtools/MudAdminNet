namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// F-33 知识库级分块数值覆盖（<c>null</c> 字段表示沿用全局 <c>AiRagOptions</c>）。
/// <para>只覆盖数值，不覆盖 <c>ChunkingStrategy</c>：策略覆盖会让"同一部署两套分块语义"扩散到
/// 坐标契约、父子块与召回调试的所有断言里，爆炸半径远超收益（§3.7 裁定）。</para>
/// </summary>
/// <param name="TargetChars">目标字符数覆盖。</param>
/// <param name="OverlapChars">重叠字符数覆盖。</param>
public sealed record ChunkSizingOverride(int? TargetChars, int? OverlapChars)
{
    /// <summary>无覆盖（全部沿用全局值）；用于索引器在知识库未配置覆盖时免分支传参。</summary>
    public static readonly ChunkSizingOverride None = new(null, null);

    /// <summary>是否至少覆盖了一个数值。</summary>
    public bool HasOverride => TargetChars is not null || OverlapChars is not null;
}
