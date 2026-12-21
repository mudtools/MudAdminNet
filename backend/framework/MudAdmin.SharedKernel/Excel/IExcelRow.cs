namespace MudAdmin.SharedKernel.Excel;

/// <summary>
/// 导入行模型可选接口：实现后由 Excel 适配器回填 Excel 行号，
/// 供逐行错误定位使用（如树形批量导入）。未实现的行模型行为不变。
/// </summary>
public interface IExcelRow
{
    /// <summary>Excel 行号（1 基，与用户在 Excel 中看到的行号一致）</summary>
    int RowNumber { get; set; }
}
