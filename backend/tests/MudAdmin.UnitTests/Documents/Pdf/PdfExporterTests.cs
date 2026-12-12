using Microsoft.Extensions.Options;

using PdfSharp.Pdf.IO;

using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Documents.Common;
using MudAdmin.Documents.Excel;
using MudAdmin.Documents.Pdf;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Documents.Pdf;

/// <summary>PDF 导出：端口形态、分页、行数闸门与共享取值逻辑。</summary>
public sealed class PdfExporterTests
{
    private sealed class Row
    {
        [ExcelColumn("姓名", Order = 1)]
        public string Name { get; init; } = string.Empty;

        [ExcelColumn("状态", Order = 2, DictType = "sys_status")]
        public string Status { get; init; } = string.Empty;

        [ExcelColumn("创建时间", Order = 3)]
        public DateTime CreatedAt { get; init; }

        [ExcelColumn("备注", Order = 4)]
        public string? Remark { get; init; }
    }

    [Fact]
    public async Task 导出PDF包含有效文件头且数据自动分页()
    {
        var rows = Enumerable.Range(0, 500)
            .Select(i => new Row
            {
                Name = $"用户{i}",
                Status = "0",
                CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Remark = "备注"
            })
            .ToList();

        var bytes = await CreateExporter().ExportAsync(rows, "用户数据");

        Assert.True(bytes.Length > 1000);
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
        using var document = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import);
        Assert.True(document.PageCount > 1, "500 行数据应跨页");
    }

    [Fact]
    public async Task 超过PDF行数上限抛业务异常()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(i => new Row { Name = $"用户{i}", Status = "0" })
            .ToList();

        var exporter = CreateExporter(new PdfOptions { MaxExportRows = 2 });

        var error = await Assert.ThrowsAsync<ServiceException>(
            () => exporter.ExportAsync(rows, "用户数据"));
        Assert.Contains("单次导出上限 2 行", error.Message);
    }

    [Fact]
    public async Task 未声明ExcelColumn列时直接失败()
    {
        var exporter = CreateExporter();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => exporter.ExportAsync(new List<object> { new() }, "无列"));
    }

    [Fact]
    public async Task 动态导出支持展示时区时间列()
    {
        var headers = new[] { "名称", "创建时间" };
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "张三", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) }
        };

        var bytes = await CreateExporter(timeZone: "Asia/Shanghai")
            .ExportDynamicAsync(headers, rows, "动态数据");

        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
    }

    [Fact]
    public void 共享取值逻辑把字典值转成标签()
    {
        var column = ExcelColumnMap.Of<Row>().Single(a => a.Attribute.Name == "状态");
        var dict = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["sys_status"] = new Dictionary<string, string> { ["0"] = "正常", ["1"] = "停用" }
        };

        var label = ExportValueResolver.ResolveText("0", column, dict);

        Assert.Equal("正常", label);
    }

    private static PdfExporter CreateExporter(PdfOptions? pdf = null, ExcelOptions? excel = null,
        string timeZone = "UTC", IDictService? dict = null)
        => new(dict ?? ExcelTestSupport.DictStub(),
            Options.Create(new DisplayOptions { TimeZone = timeZone }),
            Options.Create(excel ?? new ExcelOptions()),
            Options.Create(pdf ?? new PdfOptions()));
}
