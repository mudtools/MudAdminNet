using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// OCR 人工校对载荷的形状常量：字符串值保持小写/蛇形（落库与前端契约稳定），成员名一律 PascalCase。
/// </summary>
public static class AiKnowledgeOcrProofreadShape
{
    /// <summary>可编辑行项类型。</summary>
    public const string LineItemType = "line";

    /// <summary>锁定只读块项类型（未解锁表格、空占位区域）。</summary>
    public const string LockedSectionItemType = "lockedSection";

    /// <summary>行来源：机器基线。</summary>
    public const string OriginBaseline = "baseline";

    /// <summary>行来源：人工补录。</summary>
    public const string OriginManual = "manual";

    /// <summary>行来自 OCR 识别。</summary>
    public const string SourceKindOcr = "ocr";

    /// <summary>行来自 PDF 文字层。</summary>
    public const string SourceKindTextLayer = "textLayer";

    /// <summary>行来自视觉转录。</summary>
    public const string SourceKindVision = "vision";

    /// <summary>单页最大编辑项数（防异常粘贴整本书）。</summary>
    public const int MaxItemsPerPage = 1_000;

    /// <summary>单行文本最大字符数。</summary>
    public const int MaxLineTextLength = 2_000;

    /// <summary>单行最多归并的基线行数（一次「合并」操作的上限）。</summary>
    public const int MaxOriginLineIdsPerItem = 200;

    /// <summary>标题回写长度上限；超长标题不进 Heading，避免污染分块前缀。</summary>
    public const int MaxHeadingLength = 200;

    /// <summary>页内参与 LCS 对齐的行数上限；超限退化为精确文本对齐。</summary>
    public const int MaxLcsLinesPerPage = 1_000;

    /// <summary>文本相似度达到该值即视为同一行被机器改进。</summary>
    public const double LineSimilarityThreshold = 0.6;
}

/// <summary>基线组内一行；<see cref="LineId"/> 由组下标与组内序号拼装，单次快照内唯一。</summary>
public sealed record AiKnowledgeOcrBaselineLine(
    string LineId,
    string Text,
    double? Left,
    double? Top,
    double? Right,
    double? Bottom,
    double? Score);

/// <summary>
/// 基线片段对应的行组；<see cref="GroupIndex"/> 与基线 <c>DocumentSection</c> 下标一一对应。
/// <para><see cref="Locked"/> 为 true 的组不进入扁平编辑序列，只能作为锁定卡片原样保留或整体解锁转文本。</para>
/// </summary>
public sealed record AiKnowledgeOcrBaselineGroup(
    int GroupIndex,
    int? Page,
    string SourceKind,
    string SectionKind,
    bool HasTableHtml,
    bool Locked,
    double? AnchorTop,
    IReadOnlyList<AiKnowledgeOcrBaselineLine> Lines);

/// <summary>页几何（显示 pt，左上角原点）；与渲染页宽高同口径。</summary>
public sealed record AiKnowledgeOcrPageGeometry(int Page, double Width, double Height);

/// <summary>
/// 基线片段的重建材料：除图片字节外的全部元数据与只读内容。
/// <para>不含二进制图片字节；媒体引用走独立的 <c>media_refs_json</c>。</para>
/// </summary>
public sealed record AiKnowledgeOcrSectionProps(
    string Text,
    string? Heading,
    int? HeadingLevel,
    int? Page,
    string? Html,
    double? Top,
    double? Left,
    double? Confidence,
    string Kind,
    string? RegionLabel,
    string? SemanticDescription,
    bool HasTableHtml);

/// <summary>稀疏差异页载荷：只保存人工改动过的页，未修改页不出现。</summary>
public sealed record AiKnowledgeOcrProofreadPagePayload(
    int Page,
    bool OrderChanged,
    IReadOnlyList<AiKnowledgeOcrProofreadItem> Items);

/// <summary>
/// 页内编辑项：<see cref="ItemType"/> 为 line 时可编辑，为 lockedSection 时只读。
/// <para>
/// <see cref="OriginLineIds"/> 记录该行归属的基线行（可多个，合并产生）；纯人工补录为空数组。
/// 被剔除的基线行不会出现在任何行的 <see cref="OriginLineIds"/> 中，由消费方按差集推导。
/// </para>
/// </summary>
public sealed record AiKnowledgeOcrProofreadItem(
    string ItemType,
    string? OriginGroupKey,
    IReadOnlyList<string> OriginLineIds,
    string Text,
    double? Left,
    double? Top,
    double? Right,
    double? Bottom,
    double? Score,
    string Origin,
    bool Modified,
    bool NeedsReview,
    string? LockedKind,
    bool ConvertibleTable);

/// <summary>重建结果：与基线同口径的全文/片段，以及按新全文重映射区间的媒体引用。</summary>
public sealed record ProofreadAssembledDocument(
    DocumentTextResult Result,
    IReadOnlyList<DocumentMediaRef> MediaRefs);

/// <summary>单页 LCS 三方合并结果。</summary>
public sealed record ProofreadMergeResult(
    IReadOnlyList<AiKnowledgeOcrProofreadItem> Items,
    int OrphanEditCount,
    bool OrderChanged);
