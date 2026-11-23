namespace MudAdmin.SharedKernel.Excel;

/// <summary>
/// Excel 下载纯件（MIME 与文件名约定）：宿主与模块控制器共用。
/// 时间戳一律由调用方传入（禁止在纯件内取时钟，见 docs/datetime-utc-remediation-plan.md），
/// 展示时区解析由 <c>Api.Contracts/Documents/IExportNaming</c> 的实现负责。
/// FileContentResult 构造属表示层，留在各控制器/宿主私有件，不进共享内核。
/// </summary>
public static class ExcelFileNames
{
    /// <summary>xlsx MIME 类型</summary>
    public const string XlsxContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>扩展名（含点）</summary>
    public const string XlsxExtension = ".xlsx";

    /// <summary>带时间戳的导出文件名（源端习惯：名称_yyyyMMddHHmmss；时间由调用方按展示时区传入）</summary>
    public static string Timestamped(string baseName, DateTimeOffset displayNow)
        => $"{baseName}_{displayNow:yyyyMMddHHmmss}";
}
