namespace MudAdmin.Api.Contracts.Documents.Pdf;

/// <summary>
/// PDF 导出文件载荷：与 <c>ExcelFile</c> 对称，只承载控制器安全使用的纯数据。
/// 控制器统一 <c>return File(file.Content, PdfFile.ContentType, file.FileName)</c>，
/// 由 ASP.NET Core 负责 RFC 5987 中文文件名编码。
/// </summary>
/// <param name="Content">PDF 字节流</param>
/// <param name="FileNameWithoutExtension">不含扩展名的文件名（通常为"名称_yyyyMMddHHmmss"）</param>
public sealed record PdfFile(byte[] Content, string FileNameWithoutExtension)
{
    /// <summary>PDF MIME 类型</summary>
    public const string ContentType = "application/pdf";

    /// <summary>带扩展名的下载文件名；空名回退"导出数据"</summary>
    public string FileName =>
        (string.IsNullOrWhiteSpace(FileNameWithoutExtension) ? "导出数据" : FileNameWithoutExtension) + ".pdf";
}
