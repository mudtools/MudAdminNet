using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Documents.Excel;

/// <summary>
/// Excel 导入端口（对应源 ExcelBuilder.read(stream, clazz).doRead()）。
/// 失败语义分两层：文件级问题（缺工作表/缺表头/缺必填列/超限/流损坏）抛业务异常整体失败；
/// 行级问题（必填为空、格式错误、类型不支持）只跳过该行并在 <see cref="ExcelReadResult{T}.Errors"/> 登记。
/// </summary>
public interface IExcelImporter
{
    /// <summary>读取首个工作表为行模型集合（表头按列名匹配，整行空白静默跳过）</summary>
    ExcelReadResult<T> Import<T>(Stream stream, CancellationToken ct = default) where T : new();
}
