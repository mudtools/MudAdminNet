using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Documents.Common;

/// <summary>
/// 导出文件名实现：把 <see cref="TimeProvider"/> 的 UTC 时刻换算到展示时区（<c>Display:TimeZone</c>）后交给纯函数。
/// 时区非法由 <see cref="DisplayOptions.Resolve"/> 回退 UTC，不阻断导出。Excel 与 PDF 共用。
/// </summary>
public sealed class ExportNaming(TimeProvider timeProvider, IOptions<DisplayOptions> displayOptions)
    : IExportNaming
{
    private readonly TimeZoneInfo _displayZone = displayOptions.Value.Resolve();

    public string Timestamped(string baseName)
        => ExcelFileNames.Timestamped(baseName, TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), _displayZone));
}
