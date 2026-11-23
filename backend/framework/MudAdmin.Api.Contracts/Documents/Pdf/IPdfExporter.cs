namespace MudAdmin.Api.Contracts.Documents.Pdf;

/// <summary>
/// PDF 导出端口：与 <c>IExcelExporter</c> 保持相同的调用形态，
/// 复用 <c>SharedKernel.Excel.ExcelColumnAttribute</c> 的列映射与导出配置。
/// 只暴露字节流，不泄漏 PDFsharp/MigraDoc 类型；实现见 <c>MudAdmin.Documents.Pdf.PdfExporter</c>。
/// </summary>
public interface IPdfExporter
{
    /// <summary>按 <c>ExcelColumnAttribute</c> 映射导出表格 PDF（A4，默认横向）</summary>
    Task<byte[]> ExportAsync<T>(IReadOnlyCollection<T> rows, string title, CancellationToken ct = default);

    /// <summary>
    /// 动态列导出（单据字段随表单变化）：表头与每行列数一致，
    /// 单元格值支持 string / 数值 / bool / DateTime（DateTime 按展示时区写出）。
    /// </summary>
    Task<byte[]> ExportDynamicAsync(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<object?>> rows,
        string title, CancellationToken ct = default);
}
