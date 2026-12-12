using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 知识库级分块<b>数值</b>覆盖的取值域与配对规则（单一事实源）。
/// <para>
/// 覆盖范围严格限定为 <c>ChunkTargetChars</c> / <c>ChunkOverlapChars</c> 两个数值，<b>不含策略覆盖</b>
/// （§3.7 裁定：策略覆盖的爆炸半径远大于数值覆盖，而全局策略已能覆盖四类分块缺陷）。
/// </para>
/// <para>
/// 校验必须与全局值一起做：只覆盖其中一个时另一个仍取全局值，
/// 单独校验覆盖值会放过“重叠 ≥ 目标”这种在索引期必然出错的组合。
/// 因此写入侧（命令处理器）与运行侧（<c>KnowledgeChunker</c>）共用本类型，避免两套规则漂移。
/// </para>
/// <para>
/// 字符模式的重叠是<b>前缀回填</b>语义（块文本 = 上一块尾部 + 本块正文），重叠过大会让块向量文本长度逼近两倍目标、
/// 并产生大量近重复块，故额外限制「重叠 ≤ 目标的一半」（与 token 模式保持一致）。
/// </para>
/// </summary>
public static class AiKnowledgeChunkSizing
{
    /// <summary>目标字符数下限：低于该值块会碎到连一个完整句子都装不下，召回质量与向量成本同时恶化。</summary>
    public const int MinTargetChars = 100;

    /// <summary>目标字符数上限：高于该值单块可能超过 embedding 输入上限，索引期才报错更难排查。</summary>
    public const int MaxTargetChars = 8_000;

    /// <summary>
    /// 解析覆盖值与全局默认值，得到最终生效的一对数值并校验。
    /// <para>只对<b>显式覆盖</b>的值做取值域校验，全局值由启动期 <c>ConfigConsistencyValidator</c> 负责，
    /// 这里不重复收紧（否则会给纯全局部署引入行为变化）。</para>
    /// </summary>
    public static (int TargetChars, int OverlapChars) Resolve(int? targetChars, int? overlapChars,
        int globalTargetChars, int globalOverlapChars)
    {
        if (targetChars is { } overrideTarget && overrideTarget is < MinTargetChars or > MaxTargetChars)
        {
            throw new DomainException(
                $"分块目标字符数必须在 {MinTargetChars}~{MaxTargetChars} 之间（当前 {overrideTarget}）");
        }
        if (overlapChars is < 0)
        {
            throw new DomainException($"分块重叠字符数不能为负数（当前 {overlapChars}）");
        }

        var target = targetChars ?? globalTargetChars;
        var overlap = overlapChars ?? globalOverlapChars;
        if (overlap >= target)
        {
            throw new DomainException($"分块重叠字符数必须小于目标字符数（当前 {overlap}/{target}）");
        }

        // 前缀回填语义下块文本长度 ≈ 目标 + 重叠：重叠超过一半会让 embedding 输入体积翻倍、
        // 并制造大量近重复块（检索期才由去重补救，属于事后治理），因此在源头收紧。
        if (overlap * 2 > target)
        {
            throw new DomainException(
                $"分块重叠字符数不能超过目标字符数的一半（当前 {overlap}/{target}）：重叠过大将放大块体积并产生大量近重复分段");
        }

        return (target, overlap);
    }

    /// <summary>写入前校验：与 <see cref="Resolve"/> 同一套规则，避免非法值落库后到索引期才失败。</summary>
    public static void EnsureValid(int? targetChars, int? overlapChars, int globalTargetChars, int globalOverlapChars)
        => Resolve(targetChars, overlapChars, globalTargetChars, globalOverlapChars);
}
