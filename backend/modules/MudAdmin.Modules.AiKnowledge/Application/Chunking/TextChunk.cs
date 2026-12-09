namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块结果（模块内富模型）。
/// <para>
/// <b>坐标契约</b>（四条不变量由 <c>ChunkCoordinateContractTests</c> 强制）：
/// </para>
/// <list type="number">
/// <item><description><see cref="PrefixText"/> 为空时：<c>fullText[StartPosition..EndPosition] == Text</c>。</description></item>
/// <item><description><see cref="PrefixText"/> 非空时：<c>Text == PrefixText + fullText[StartPosition..EndPosition]</c>。</description></item>
/// <item><description>任意策略下 <c>0 &lt;= StartPosition &lt; EndPosition &lt;= fullText.Length</c>。</description></item>
/// <item><description>父子模式下子块区间必须落在父块区间内。</description></item>/// </list>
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

    /// <summary>片段起始字符的页内坐标（pt，左上原点 y 向下）；缺失（无版面/坐标信息）时为 null。</summary>
    public double? Top { get; init; }

    /// <summary>片段起始字符的页内横坐标（pt，左缘为 0）；缺失时为 null。</summary>
    public double? Left { get; init; }

    /// <summary>
    /// 父块键（父子隐藏父行模型）：同一父块下的子行共享，父行自身也带同一个键；
    /// 非父子模式为 null。检索期按 <c>(ParentKey, DocumentId)</c> 把命中子行提升为父行。
    /// </summary>
    public string? ParentKey { get; init; }

    /// <summary>是否参与召回；父行为 false（隐藏行），其余为 true。</summary>
    public bool IsVisible { get; init; } = true;

    /// <summary>qa 预设从原文解析出的真实问题（写入既有 questions 列并参与关键词通道）；其他策略为 null。</summary>
    public string? Questions { get; init; }
}
