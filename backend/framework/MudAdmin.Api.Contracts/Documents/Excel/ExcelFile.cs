using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Api.Contracts.Documents.Excel;

/// <summary>
/// 导出文件载荷（对应源 ExcelBuilder.toResponse 的 MIME + 文件名约定）：
/// 只承载三方都安全的纯数据，控制器统一 <c>return File(file.Content, ExcelFile.ContentType, file.FileName)</c>，
/// 由 ASP.NET Core 负责 RFC 5987 中文文件名编码。
/// 放 Contracts 是因为 Workflow 模块控制器也要用，而模块不能引用 MudAdmin.Api。
/// </summary>
/// <param name="Content">xlsx 字节流</param>
/// <param name="FileNameWithoutExtension">不含扩展名的文件名（通常为"名称_yyyyMMddHHmmss"）</param>
public sealed record ExcelFile(byte[] Content, string FileNameWithoutExtension)
{
    /// <summary>xlsx MIME 类型</summary>
    public const string ContentType = ExcelFileNames.XlsxContentType;

    /// <summary>带扩展名的下载文件名；空名回退"导出数据"</summary>
    public string FileName =>
        (string.IsNullOrWhiteSpace(FileNameWithoutExtension) ? "导出数据" : FileNameWithoutExtension)
        + ExcelFileNames.XlsxExtension;
}
