using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 配置 → <see cref="DocumentExtractionLimits"/> 的<b>唯一</b>映射点（docs/PRD/PRD-24 §7.2）。
/// <para>
/// 为什么必须单点：抽取结果缓存键与索引 digest 都按“生效值”计算。
/// 一旦附件路径、索引路径各自映射一遍，很容易出现“索引器以为版面开着、抽取器按关闭执行”，
/// 于是改了开关 digest 不变、旧分段被静默复用（比崩溃更难查）。
/// 因此这里只做两件事：<b>体积/页数/DPI 的来源选择</b> 与 <b>Rag 开关 + 模型规格的统一附加</b>。
/// </para>
/// <para>
/// 放在 Contracts 而不是 Documents：索引模块只允许引用 SharedKernel / Api.Contracts /
/// Infrastructure.Abstractions（ArchTests 门禁），拿不到 Documents 内部类型；
/// 而映射需要同时读 <see cref="AiAttachmentOptions"/> 与 <see cref="AiRagOptions"/>，
/// 只有 Contracts 这一层能同时看见二者。
/// </para>
/// </summary>
public static class DocumentExtractionLimitsFactory
{
    /// <summary>
    /// 对话附件 / 文档工具路径：体积、页数、DPI 取附件配置（元数据上更贴近用户单次上传）。
    /// </summary>
    public static DocumentExtractionLimits ForAttachment(AiAttachmentOptions attachment, AiRagOptions rag)
        // 附件链路只用 Text（对话上下文），绝不为它付视觉模型成本：区域描述强制关闭。
        => ApplyRagSwitches(new DocumentExtractionLimits(attachment.MaxFileChars, attachment.MaxPdfPages,
            MaxOcrPages: attachment.PdfOcrMaxPages,
            OcrBudgetSeconds: attachment.PdfOcrBudgetSeconds,
            RenderDpi: attachment.PdfRenderDpi), rag) with { RegionDescriptionEnabled = false };

    /// <summary>
    /// 知识库索引路径：页数/时长/DPI 由文档解析档位（Basic/Enhanced/Vision）决定，
    /// 由调用方算好传入；<b>开关与模型规格仍来自同一份全局配置</b>，不许各写一套。
    /// </summary>
    public static DocumentExtractionLimits ForIndex(AiRagOptions rag, int maxOcrPages, int ocrBudgetSeconds,
        int renderDpi)
        => ApplyRagSwitches(new DocumentExtractionLimits(rag.MaxDocumentChars, rag.MaxPdfPages,
            MaxOcrPages: maxOcrPages, OcrBudgetSeconds: ocrBudgetSeconds, RenderDpi: renderDpi), rag);

    /// <summary>
    /// 追加 Rag 侧抽取语义开关与模型规格（所有路径共用，保证 digest 口径一致）。
    /// <para>
    /// 自带体积/页数策略的调用方（如远程文件工具的 <c>RemoteFile:MaxChars</c>）必须经本方法附加开关，
    /// 否则“配置里关了版面/印章，工具路径却照旧打开”这类不一致只能靠读代码才能发现。
    /// </para>
    /// </summary>
    public static DocumentExtractionLimits ApplyRagSwitches(DocumentExtractionLimits limits, AiRagOptions rag)
        => limits with
        {
            OcrModelSize = DocumentOcrModelSizeParser.Parse(rag.OcrModelSize),
            LayoutAnalysisEnabled = rag.LayoutAnalysisEnabled,
            OrientationCorrectionEnabled = rag.OrientationCorrectionEnabled,
            UnwarpEnabled = rag.UnwarpEnabled,
            SealRecognitionEnabled = rag.SealRecognitionEnabled,
            RegionDescriptionEnabled = rag.RegionDescriptionEnabled,
            RegionDescribeModel = rag.RegionDescribeModel,
            RegionDescribeMaxCount = rag.RegionDescribeMaxCount,
            RegionDescribeBudgetSeconds = rag.RegionDescribeBudgetSeconds,
        };
}
