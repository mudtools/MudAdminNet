namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 导出文件名端口：把"当前时刻"换算到展示时区（<c>Display:TimeZone</c>）后生成时间戳。
/// 时间戳格式化本身是纯函数（SharedKernel.Excel.ExcelFileNames），本端口只负责时区与时钟。
/// Excel 与 PDF 导出共用；放在 Contracts 是因为 Workflow 模块控制器也要用，而模块不能引用 MudAdmin.Api。
/// </summary>
public interface IExportNaming
{
    /// <summary>带时间戳的导出文件名（不含扩展名），时间取展示时区</summary>
    string Timestamped(string baseName);
}
