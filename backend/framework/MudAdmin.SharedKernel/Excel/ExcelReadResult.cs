namespace MudAdmin.SharedKernel.Excel;

/// <summary>
/// 行级导入错误（含 Excel 行号与列名，面向用户直接展示）：
/// 文件级问题（缺表头/缺必填列/超限）仍整体抛 <c>ServiceException</c>，
/// 行级问题（必填为空、格式错误、类型不支持）只跳过该行并在此登记。
/// </summary>
/// <param name="RowNumber">Excel 行号（1 基，与用户在 Excel 中看到的行号一致）</param>
/// <param name="Column">列标题（表头文案）</param>
/// <param name="Message">中文原因</param>
public sealed record ExcelRowError(int RowNumber, string? Column, string Message)
{
    /// <summary>面向用户的一行文案：第 N 行'列名'：原因</summary>
    public override string ToString()
        => Column is null ? $"第 {RowNumber} 行：{Message}" : $"第 {RowNumber} 行'{Column}'：{Message}";
}

/// <summary>导入读取结果：成功行 + 行级错误（错误行不进 <see cref="Rows"/>）</summary>
/// <typeparam name="T">导入行模型</typeparam>
public sealed record ExcelReadResult<T>(IReadOnlyList<T> Rows, IReadOnlyList<ExcelRowError> Errors)
{
    /// <summary>
    /// 参与解析的数据行总数（成功行 + 失败行，按行号去重）。
    /// 同一行可能命中多个列错误，直接相加会重复计数；被适配器跳过的行也不在 <see cref="Rows"/> 中。
    /// </summary>
    public int Total => Rows.Count + Errors.Select(static error => error.RowNumber).Distinct().Count();
}
