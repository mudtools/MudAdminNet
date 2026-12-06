namespace MudAdmin.Api.Contracts.Documents.Excel;

/// <summary>
/// Excel 导出端口（对应源 ExcelBuilder.of(list, clazz).sheetName(...).toResponse(...)）。
/// 只暴露字节流，不泄漏 NPOI 类型；实现见 <c>MudAdmin.Documents.Excel.ExcelExporter</c>。
/// </summary>
public interface IExcelExporter
{
    /// <summary>按 SharedKernel.Excel.ExcelColumnAttribute 映射导出首个工作表</summary>
    Task<byte[]> ExportAsync<T>(IReadOnlyCollection<T> rows, string sheetName, CancellationToken ct = default);

    /// <summary>
    /// 动态列导出（单据字段随表单变化）：表头与每行列数一致，
    /// 单元格值支持 string / 数值 / bool / DateTime（DateTime 按展示时区写出）。
    /// </summary>
    Task<byte[]> ExportDynamicAsync(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<object?>> rows,
        string sheetName, CancellationToken ct = default);

    /// <summary>
    /// 多工作表导出（AI 生成 xlsx 复用）：每个元组一个 sheet，表头与每行列数一致；
    /// 版面（表头样式/冻结首行/列宽）与动态导出共用同一份实现。
    /// </summary>
    Task<byte[]> ExportSheetsAsync(
        IReadOnlyList<(string SheetName, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<object?>> Rows)>
            sheets,
        string fileNameBase, CancellationToken ct = default);
}
