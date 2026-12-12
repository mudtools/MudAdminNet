using Microsoft.Extensions.Options;

using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

using NSubstitute;

using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Documents.Excel;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Testing;

/// <summary>Excel 测试夹具：构造导出器/导入器、读回工作簿、拼装 xlsx 字节流。</summary>
internal static class ExcelTestSupport
{
    /// <summary>字典替身：默认所有类型返回空映射（等价"字典未配置"），可按需预设</summary>
    public static IDictService DictStub(Dictionary<string, IReadOnlyDictionary<string, string>>? maps = null)
    {
        var dict = Substitute.For<IDictService>();
        dict.GetAllDictAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => maps is not null && maps.TryGetValue(call.ArgAt<string>(0), out var map)
                ? map
                : new Dictionary<string, string>());
        return dict;
    }

    public static ExcelExporter CreateExporter(IDictService? dict = null, string timeZone = "UTC",
        ExcelOptions? options = null)
        => new(dict ?? DictStub(),
            Options.Create(new DisplayOptions { TimeZone = timeZone }),
            Options.Create(options ?? new ExcelOptions()));

    public static ExcelImporter CreateImporter(ExcelOptions? options = null)
        => new(Options.Create(options ?? new ExcelOptions()));

    /// <summary>读回导出的工作簿（调用方负责 Dispose）</summary>
    public static IWorkbook Open(byte[] bytes) => WorkbookFactory.Create(new MemoryStream(bytes));

    /// <summary>数据格式串（如 "yyyy-mm-dd"）</summary>
    public static string DataFormatOf(IWorkbook workbook, ICell cell)
        => workbook.CreateDataFormat().GetFormat(cell.CellStyle.DataFormat);

    /// <summary>构造仅含指定表头的工作簿字节流</summary>
    public static byte[] HeaderOnly(params string[] headers)
    {
        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        var row = sheet.CreateRow(0);
        for (var i = 0; i < headers.Length; i++)
        {
            row.CreateCell(i).SetCellValue(headers[i]);
        }

        return ToBytes(workbook);
    }

    /// <summary>按"表头 + 若干单元格写入委托"拼装工作簿（rowIndex 从 1 开始）</summary>
    public static byte[] Build(string[] headers, params Action<IRow>[] rows)
    {
        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        var header = sheet.CreateRow(0);
        for (var i = 0; i < headers.Length; i++)
        {
            header.CreateCell(i).SetCellValue(headers[i]);
        }

        for (var i = 0; i < rows.Length; i++)
        {
            rows[i](sheet.CreateRow(i + 1));
        }

        return ToBytes(workbook);
    }

    public static byte[] ToBytes(IWorkbook workbook)
    {
        using var buffer = new MemoryStream();
        workbook.Write(buffer, true);
        return buffer.ToArray();
    }

    /// <summary>在 xlsx 字节流中检索文本（xlsx 为 zip，共享字符串表为明文）</summary>
    public static string SharedStrings(byte[] bytes) => ReadEntry(bytes, "xl/sharedStrings.xml");

    /// <summary>首个工作表的 XML（校验冻结窗格/自动筛选等结构性内容）</summary>
    public static string WorksheetXml(byte[] bytes) => ReadEntry(bytes, "xl/worksheets/sheet1.xml");

    private static string ReadEntry(byte[] bytes, string entryName)
    {
        using var stream = new MemoryStream(bytes);
        using var archive = new System.IO.Compression.ZipArchive(stream,
            System.IO.Compression.ZipArchiveMode.Read);
        var entry = archive.GetEntry(entryName);
        if (entry is null)
        {
            return string.Empty;
        }

        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }
}
