using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>页内区域去重结果：保留片段与对齐行框、剔除数量与逐项审计。</summary>
internal sealed record LayoutDedupResult(
    IReadOnlyList<DocumentSection> Sections,
    IReadOnlyList<IReadOnlyList<DocumentLineBox>> Groups,
    int RemovedSpanCount,
    int RemovedCharCount,
    IReadOnlyList<LayoutFilterAuditItem> AuditItems);
