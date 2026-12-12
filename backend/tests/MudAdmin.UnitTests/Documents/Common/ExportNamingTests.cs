using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Documents.Common;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Documents.Common;

/// <summary>导出文件名：展示时区时间戳与非法时区回退。</summary>
public class ExportNamingTests
{
    private static readonly DateTimeOffset UtcNow = new(2026, 11, 21, 16, 30, 45, TimeSpan.Zero);

    [Theory]
    [InlineData("UTC", "20261121163045")]
    [InlineData("Asia/Shanghai", "20261122003045")]
    public void 时间戳应取展示时区(string timeZone, string expected)
    {
        var naming = new ExportNaming(new FakeTimeProvider(UtcNow),
            Options.Create(new DisplayOptions { TimeZone = timeZone }));

        Assert.Equal("操作日志_" + expected, naming.Timestamped("操作日志"));
    }

    [Fact]
    public void 非法时区应回退UTC()
    {
        var naming = new ExportNaming(new FakeTimeProvider(UtcNow),
            Options.Create(new DisplayOptions { TimeZone = "Not/AZone" }));

        Assert.Equal("请假_20261121163045", naming.Timestamped("请假"));
    }

    [Fact]
    public void 纯函数应只做格式化()
    {
        Assert.Equal("用户数据_20260102030405",
            ExcelFileNames.Timestamped("用户数据", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)));
        Assert.Equal(".xlsx", ExcelFileNames.XlsxExtension);
    }
}
