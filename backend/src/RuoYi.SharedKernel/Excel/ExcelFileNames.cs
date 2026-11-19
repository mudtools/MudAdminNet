namespace RuoYi.SharedKernel.Excel;

/// <summary>
/// Excel 下载纯件（MIME 与文件名约定）：宿主与模块控制器共用。
/// FileContentResult 构造属表示层，留在各控制器/宿主私有件，不进共享内核。
/// </summary>
public static class ExcelFileNames
{
    /// <summary>xlsx MIME 类型</summary>
    public const string XlsxContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>带时间戳的导出文件名（源端习惯：名称_yyyyMMddHHmmss；时间取 UTC，避免服务器时区依赖）</summary>
    public static string TimestampedName(string baseName)
        => $"{baseName}_{DateTime.UtcNow:yyyyMMddHHmmss}";
}