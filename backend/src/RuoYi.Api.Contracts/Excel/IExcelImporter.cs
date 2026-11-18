namespace RuoYi.Api.Contracts.Excel;

/// <summary>Excel 导入端口（对应源 ExcelBuilder.read(stream, clazz).doRead()）</summary>
public interface IExcelImporter
{
    /// <summary>读取首个工作表为行模型集合（表头按列名匹配，缺失必填列直接失败）</summary>
    IReadOnlyList<T> Import<T>(Stream stream) where T : new();
}
