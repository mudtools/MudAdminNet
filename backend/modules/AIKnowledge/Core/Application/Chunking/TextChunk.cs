using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Chunking;

/// <summary>
/// 分块结果（模块内富模型）。<b>坐标契约</b>（四条不变量由 <c>ChunkCoordinateContractTests</c> 强制）：
/// <list type="number">
/// <item><see cref="PrefixText"/> 为空时 <c>fullText[StartPosition..EndPosition] == Text</c>，否则 <c>Text == PrefixText + 该切片</c>。</item>
/// <item><c>0 &lt;= StartPosition &lt;= EndPosition &lt;= fullText.Length</c>；仅空正文语义占位块允许零长区间，其余须 <c>Start &lt; End</c>。</item>
/// <item>父子模式下子块区间必须落在父块区间内。</item>
/// </list>
/// <see cref="Text"/> 是完整喂养文本（embedding 与上下文均用它，可含前缀），前缀单列 <see cref="PrefixText"/>；两个位置属性为全文 UTF-16 字符区间，供引用回链。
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

    /// <summary>
    /// 所属标题层级（1 起，与 <see cref="MudAdmin.Api.Contracts.Documents.DocumentSection.HeadingLevel"/> 对齐）；
    /// 编译期结构树据此还原“章—节—小节”层级，无层级信息时为 null。
    /// </summary>
    public int? HeadingLevel { get; init; }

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

    /// <summary>
    /// 分块阶段直接产出的关键词（英文逗号分隔）：当前唯一来源是区域的 <see cref="SemanticDescription"/>。
    /// <para>
    /// 为什么必须由分块阶段携带：纯图形/空表区域没有正文，描述只能经关键词通道与向量文本回退进入索引；
    /// 若等增强器按 <see cref="Text"/> 生成，空正文块将拿不到任何关键词（docs/需求说明-06-AI知识库.md）。
    /// </para>
    /// </summary>
    public string? Keywords { get; init; }

    /// <summary>
    /// 所属区域的语义描述（视觉模型产出，仅图形/表格/印章区域可能有）；
    /// <b>不参与坐标契约、不作为可引用正文</b>，只用于关键词通道与空正文块的向量文本回退（docs/需求说明-06-AI知识库.md）。
    /// </summary>
    public string? SemanticDescription { get; init; }

    /// <summary>所属版面区域的原始标签（如 <c>image</c>/<c>table</c>），供索引侧识别占位块来源。</summary>
    public string? RegionLabel { get; init; }

    /// <summary>
    /// 块级摘要：索引期由增强器对长块生成的一句话概述，进向量拼接与关键词通道；
    /// 分块阶段自身不产出（区域描述是另一个语义来源），未启用时为 null。
    /// </summary>
    public string? Summary { get; init; }

    /// <summary>
    /// 多模态媒体引用 JSON（页码/字符锚点/OSS 缩略图键）；无媒体为 null。
    /// 仅随分段落库供召回侧展示与鉴权读取，不作为可引用正文、不参与坐标契约。
    /// </summary>
    public string? MediaRefsJson { get; init; }

    /// <summary>
    /// 切块来源：auto/manual/dsl（对齐 <c>AiKnowledgeChunk.SourceKind*</c>）；
    /// 由门面按生效配置补写，策略内部保持为空。
    /// </summary>
    public string? SourceKind { get; init; }

    /// <summary>
    /// 块内容类别（text/table/placeholder/hidden_parent）：坐标契约、占位治理与容量口径的唯一依据，
    /// 与 <see cref="SourceKind"/> 正交。
    /// </summary>
    public string ContentKind { get; init; } = ChunkContentKind.Text;

    /// <summary>产出本块的切块管线版本主键；自动切块为空。</summary>
    public long? PipelineVersionId { get; init; }
}
