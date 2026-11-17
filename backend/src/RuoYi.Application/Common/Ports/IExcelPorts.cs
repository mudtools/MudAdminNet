namespace RuoYi.Application.Common.Ports;

/// <summary>
/// Excel 导出端口（对应源 ExcelBuilder.of(list, clazz).sheetName(...).toResponse(...)）。
/// 只暴露字节流，不泄漏 NPOI 类型；实现见 Infrastructure.Excel.ExcelExporter。
/// </summary>
public interface IExcelExporter
{
    /// <summary>按 SharedKernel.Excel.ExcelColumnAttribute 映射导出首个工作表</summary>
    Task<byte[]> ExportAsync<T>(IReadOnlyCollection<T> rows, string sheetName, CancellationToken ct = default);
}

/// <summary>Excel 导入端口（对应源 ExcelBuilder.read(stream, clazz).doRead()）</summary>
public interface IExcelImporter
{
    /// <summary>读取首个工作表为行模型集合（表头按列名匹配，缺失必填列直接失败）</summary>
    IReadOnlyList<T> Import<T>(Stream stream) where T : new();
}
