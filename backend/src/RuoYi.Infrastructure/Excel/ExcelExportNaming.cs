using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Excel;
using RuoYi.SharedKernel.Excel;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Excel;

/// <summary>
/// 导出文件名实现：把 <see cref="TimeProvider"/> 的 UTC 时刻换算到展示时区（<c>Display:TimeZone</c>）后交给纯函数。
/// 时区非法由 <see cref="DisplayOptions.Resolve"/> 回退 UTC，不阻断导出。
/// </summary>
public sealed class ExcelExportNaming(TimeProvider timeProvider, IOptions<DisplayOptions> displayOptions)
    : IExcelExportNaming
{
    private readonly TimeZoneInfo _displayZone = displayOptions.Value.Resolve();

    public string Timestamped(string baseName)
        => ExcelFileNames.Timestamped(baseName, TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), _displayZone));
}
