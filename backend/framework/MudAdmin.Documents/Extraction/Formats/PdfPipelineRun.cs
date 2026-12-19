using MudAdmin.Documents.Extraction.Pdf;

namespace MudAdmin.Documents.Extraction.Formats;

/// <summary>
/// 单篇 PDF 的页级流水线产物：按页号对齐的结果数组 + 实际渲染成功的页集合。
/// <para>结果数组下标即页号 - 1，消费端据此顺序归并；未渲染的页由流水线在主线程补齐。</para>
/// </summary>
internal sealed record PdfPipelineRun(
    PdfPageOutcome?[] Outcomes,
    HashSet<int> RenderedPages,
    bool PageCountTruncated);
