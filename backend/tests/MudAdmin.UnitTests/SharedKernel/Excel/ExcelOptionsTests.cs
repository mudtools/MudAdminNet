using Microsoft.Extensions.Configuration;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.SharedKernel.Excel;

/// <summary>Excel 资源闸门配置：默认值与配置节绑定。</summary>
public class ExcelOptionsTests
{
    [Fact]
    public void 默认值应启用保护闸门()
    {
        var options = new ExcelOptions();

        Assert.Equal(5000, options.MaxImportRows);
        Assert.Equal(10 * 1024 * 1024, options.MaxImportBytes);
        Assert.Equal(50_000, options.MaxExportRows);
        Assert.Equal("10MB", options.MaxImportBytesText);
    }

    [Fact]
    public void 应能从配置节绑定()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Excel:MaxImportRows"] = "100",
                ["Excel:MaxImportBytes"] = "3145728",
                ["Excel:MaxExportRows"] = "200"
            })
            .Build();

        var options = configuration.GetSection(ExcelOptions.SectionName).Get<ExcelOptions>()!;

        Assert.Equal(100, options.MaxImportRows);
        Assert.Equal(3 * 1024 * 1024, options.MaxImportBytes);
        Assert.Equal(200, options.MaxExportRows);
        Assert.Equal("3MB", options.MaxImportBytesText);
    }
}
