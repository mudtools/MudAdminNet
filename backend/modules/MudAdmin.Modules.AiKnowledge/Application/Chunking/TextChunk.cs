namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块结果（模块内富模型）。
/// <para>
/// <b>坐标契约</b>（F-24，四条不变量由 <c>ChunkCoordinateContractTests</c> 强制）：
/// </para>
/// <list type="number">
/// <item><description><see cref="PrefixText"/> 为空时：<c>fullText[StartPosition..EndPosition] == Text</c>。</description></item>
/// <item><description><see cref="PrefixText"/> 非空时：<c>Text == PrefixText + fullText[StartPosition..EndPosition]</c>。</description></item>
/// <item><description>任意策略下 <c>0 &lt;= StartPosition &lt; EndPosition &lt;= fullText.Length</c>。</description></item>
/// <item><description>父子模式下子块区间必须落在父块区间内。</description></item>
/// </list>
/// <para>
/// <see cref="Text"/> 是<b>完整喂养文本</b>（embedding 与上下文都用它，可含前缀）；前缀单独放在
/// <see cref="PrefixText"/>，因此"前缀不占坐标"与"召回行为不变"两件事同时成立。
/// <see cref="StartPosition"/>/<see cref="EndPosition"/> 为相对<b>全文</b>的 UTF-16 字符区间
/// （结构化分块的标题面包屑不改变坐标，坐标始终回链全文）；引用据此回链原文区间。
/// </para>
/// </summary>
public sealed record TextChunk
{
    /// <summary>完整喂养文本（= <see cref="PrefixText"/> + 正文区间切片）。</summary>
    public required string Text { get; init; }

    /// <summary>
    /// 前缀原文（标题面包屑 + 换行，或上一块的重叠片段）；为空表示 <see cref="Text"/> 就是正文本身。
    /// </summary>
    public string PrefixText { get; init; } = "";

    /// <summary>块在所属文档内的 0 基序号。</summary>
    public required int ChunkIndex { get; init; }

    /// <summary>块正文在源文本中的起始字符偏移（含）。</summary>
    public int StartPosition { get; init; }

    /// <summary>块正文在源文本中的结束字符偏移（不含）。</summary>
    public int EndPosition { get; init; }

    /// <summary>所属标题（结构化解析未覆盖时为 null）。</summary>
    public string? Heading { get; init; }

    /// <summary>所属页码（PDF 等分页格式；无分页概念时为 null）。</summary>
    public int? Page { get; init; }

    /// <summary>父子分块时本块所属父块正文（用于检索时喂养更大上下文）；非父子模式为 null。</summary>
    public string? ParentText { get; init; }
}
