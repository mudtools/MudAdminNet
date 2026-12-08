using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Extraction;

/// <summary>
/// 默认抽取上限的唯一来源：抽取器与缓存装饰器共用，避免二者对“不带 limits 的重载”各有一套口径。
/// </summary>
internal static class DefaultExtractionLimits
{
    public static DocumentExtractionLimits FromAttachment(AiAttachmentOptions attachment)
        => new(attachment.MaxFileChars, attachment.MaxPdfPages,
            MaxOcrPages: attachment.PdfOcrMaxPages,
            OcrBudgetSeconds: attachment.PdfOcrBudgetSeconds,
            RenderDpi: attachment.PdfRenderDpi);
}
