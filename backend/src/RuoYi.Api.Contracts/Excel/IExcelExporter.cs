namespace RuoYi.Api.Contracts.Excel;

/// <summary>
/// Excel 导出端口（对应源 ExcelBuilder.of(list, clazz).sheetName(...).toResponse(...)）。
/// 只暴露字节流，不泄漏 NPOI 类型；实现见 Infrastructure.Excel.ExcelExporter。
/// </summary>
public interface IExcelExporter
{
    /// <summary>按 SharedKernel.Excel.ExcelColumnAttribute 映射导出首个工作表</summary>
    Task<byte[]> ExportAsync<T>(IReadOnlyCollection<T> rows, string sheetName, CancellationToken ct = default);
}
