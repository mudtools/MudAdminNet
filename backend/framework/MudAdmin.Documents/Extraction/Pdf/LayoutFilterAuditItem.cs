namespace MudAdmin.Documents.Extraction.Pdf;

/// <summary>单条版面剔除 / 保留判定：原因、页与坐标、文本指纹与预览。</summary>
internal sealed record LayoutFilterAuditItem(
    string Reason,
    int Page,
    double? Top,
    double? Left,
    string TextSha256,
    int Length,
    string Preview);
