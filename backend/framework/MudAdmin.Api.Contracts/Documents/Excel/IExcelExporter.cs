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
}
