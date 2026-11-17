using Microsoft.AspNetCore.Mvc;

namespace RuoYi.Api.Excel;

/// <summary>
/// Excel 下载响应构造（对应源 ExcelBuilder.toResponse）：
/// 统一 xlsx MIME，文件名交由 FileContentResult 生成 RFC 5987 编码，避免中文乱码。
/// </summary>
public static class ExcelFileResults
{
    /// <summary>xlsx MIME 类型</summary>
    public const string XlsxContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>构造带中文文件名的 xlsx 下载结果</summary>
    public static FileContentResult Xlsx(byte[] content, string fileNameWithoutExtension)
    {
        var name = string.IsNullOrWhiteSpace(fileNameWithoutExtension) ? "导出数据" : fileNameWithoutExtension;
        return new FileContentResult(content, XlsxContentType) { FileDownloadName = name + ".xlsx" };
    }

    /// <summary>带时间戳的导出文件名（源端习惯：名称_yyyyMMddHHmmss）</summary>
    public static string TimestampedName(string baseName)
        => $"{baseName}_{DateTime.Now:yyyyMMddHHmmss}";
}
