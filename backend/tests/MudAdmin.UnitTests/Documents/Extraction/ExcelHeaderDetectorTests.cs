using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction;
using MudAdmin.Documents.Extraction.Formats;

using NPOI.SS.UserModel;
using NPOI.SS.Util;
using NPOI.XSSF.UserModel;

namespace MudAdmin.UnitTests.Documents.Extraction;

/// <summary>表头启发式/层级拼接（纯函数直测）+ 字符累计器；端到端见末尾 xlsx 用例。</summary>
public sealed class ExcelHeaderDetectorTests
{
    [Fact]
    public void 前两行存在合并区域应判为复杂表头()
    {
        var merged = new[] { new ExcelMergedRange(0, 1, 0, 1), new ExcelMergedRange(2, 2, 3, 4) };

        Assert.True(ExcelHeaderDetector.HasComplexHeader(merged));
    }

    [Fact]
    public void 仅第三行起的合并不算复杂表头()
    {
        var merged = new[] { new ExcelMergedRange(2, 3, 0, 1) };

        Assert.False(ExcelHeaderDetector.HasComplexHeader(merged));
        Assert.False(ExcelHeaderDetector.HasComplexHeader(Array.Empty<ExcelMergedRange>()));
    }

    [Fact]
    public void 连续两行像表头应探测为两级表头()
    {
        var rows = new[]
        {
            new ExcelRow(0, new List<string> { "地区", "省", "数量" }),
            new ExcelRow(1, new List<string> { "", "", "杭州" }),
            new ExcelRow(2, new List<string> { "华东", "浙江", "100" })
        };

        Assert.Equal(2, ExcelHeaderDetector.DetectHeaderRows(rows));
    }

    [Fact]
    public void 第二行像数据时停止探测保持单级表头()
    {
        var rows = new[]
        {
            new ExcelRow(0, new List<string> { "姓名", "数量" }),
            new ExcelRow(1, new List<string> { "张三", "100" })
        };

        Assert.Equal(1, ExcelHeaderDetector.DetectHeaderRows(rows));
        Assert.Equal(1, ExcelHeaderDetector.DetectHeaderRows([new ExcelRow(0, new List<string> { "姓名" })]));
    }

    [Fact]
    public void 中文表头行应判为表头()
    {
        Assert.True(ExcelHeaderDetector.RowLooksLikeHeader(new List<string> { "姓名", "数量", "" }));
    }

    [Fact]
    public void 含数字数据的行不应判为表头()
    {
        Assert.False(ExcelHeaderDetector.RowLooksLikeHeader(new List<string> { "张三", "100" }));
    }

    [Fact]
    public void 跨表头行合并单元格应拼出层级列名()
    {
        var rows = new[]
        {
            new ExcelRow(0, new List<string> { "地区", string.Empty, "省", "数量" }),
            new ExcelRow(1, new List<string> { string.Empty, string.Empty, "杭州", string.Empty })
        };
        var merged = new[] { new ExcelMergedRange(0, 1, 0, 1) };

        var headers = ExcelHeaderDetector.BuildHierarchicalHeaders(rows, 2, merged, 4);

        Assert.Equal(["地区", "地区", "省-杭州", "数量"], headers);
    }

    [Fact]
    public void 全空列应回退默认列名()
    {
        var rows = new[] { new ExcelRow(0, new List<string> { "姓名", string.Empty }) };

        var headers = ExcelHeaderDetector.BuildHierarchicalHeaders(rows, 1, Array.Empty<ExcelMergedRange>(), 2);

        Assert.Equal(["姓名", "Column_2"], headers);
    }

    [Fact]
    public void 累加器超字符阈值应置截断并拒绝继续累加()
    {
        var accumulator = new ExtractionAccumulator(maxChars: 100);

        Assert.True(accumulator.Add(200));
        Assert.False(accumulator.Add(1));
        Assert.False(accumulator.Add(1));
        Assert.True(accumulator.Truncated);
        Assert.Equal(202, accumulator.TotalChars);
    }

    [Fact]
    public void 行数类截断标记独立生效()
    {
        var accumulator = new ExtractionAccumulator(maxChars: 100);

        accumulator.MarkTruncated();

        Assert.True(accumulator.Truncated);
        Assert.Equal(0, accumulator.TotalChars);
    }

    [Fact]
    public async Task 真实工作簿多级表头应按列名输出数据段()
    {
        using var workbook = new XSSFWorkbook();
        var sheet = workbook.CreateSheet("明细");
        sheet.AddMergedRegion(new CellRangeAddress(0, 1, 0, 1));
        var header0 = sheet.CreateRow(0);
        header0.CreateCell(0).SetCellValue("地区");
        header0.CreateCell(2).SetCellValue("省");
        header0.CreateCell(3).SetCellValue("数量");
        var header1 = sheet.CreateRow(1);
        header1.CreateCell(2).SetCellValue("杭州");
        var data = sheet.CreateRow(2);
        data.CreateCell(0).SetCellValue("华东");
        data.CreateCell(1).SetCellValue("浙江");
        data.CreateCell(2).SetCellValue("杭州");
        data.CreateCell(3).SetCellValue(100);
        using var stream = new MemoryStream();
        workbook.Write(stream, leaveOpen: true);

        var result = await new ExcelFormatExtractor().ExtractAsync(
            stream.ToArray(), "a.xlsx", new DocumentExtractionLimits(10_000, 100), default);

        Assert.True(result.Success);
        Assert.Contains("省-杭州", result.Text);
        Assert.Contains("华东\t浙江\t杭州\t100", result.Text);
    }
}
