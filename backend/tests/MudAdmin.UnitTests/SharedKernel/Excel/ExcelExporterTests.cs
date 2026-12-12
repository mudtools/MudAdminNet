using NPOI.SS.UserModel;

using NSubstitute;

using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SharedKernel.Excel;

/// <summary>导出链路：标签化、长整型精度、字典批量、日期格式、时区、行数闸门、sheet 净化。</summary>
public class ExcelExporterTests
{
    /// <summary>标签化/数值/日期综合模型</summary>
    private sealed class LabelRow
    {
        [ExcelColumn("编码", Order = 1, Required = true)]
        public string? Code { get; set; }

        [ExcelColumn("数量", Order = 2)]
        public int? Amount { get; set; }

        [ExcelColumn("操作类型", Order = 3, ReadConverterExp = "0=其它,1=新增,2=修改")]
        public int BusinessType { get; set; }

        [ExcelColumn("状态", Order = 4, ReadConverterExp = "0=正常,1=停用")]
        public bool Enabled { get; set; }

        [ExcelColumn("性别", Order = 5, DictType = "sys_user_gender")]
        public int Gender { get; set; }

        [ExcelColumn("未声明字典的数值", Order = 6, DictType = "sys_normal_disable")]
        public int Status { get; set; }
    }

    /// <summary>精度/日期模型</summary>
    private sealed class PrecisionRow
    {
        [ExcelColumn("主键", Order = 1)]
        public long Id { get; set; }

        [ExcelColumn("小整数", Order = 2)]
        public int Small { get; set; }

        [ExcelColumn("仅日期", Order = 3, DateFormat = "yyyy-MM-dd")]
        public DateTime? Day { get; set; }

        [ExcelColumn("默认格式", Order = 4)]
        public DateTime? Moment { get; set; }

        [ExcelColumn("不支持格式", Order = 5, DateFormat = "yyyy-MM-ddTHH:mm:ss.fffZ")]
        public DateTime? Unsupported { get; set; }

        [CalendarDate]
        [ExcelColumn("日历日期", Order = 6)]
        public DateTime? Calendar { get; set; }
    }

    [Fact]
    public async Task 数值与布尔列声明转换表达式时应输出标签文本()
    {
        var bytes = await ExcelTestSupport.CreateExporter().ExportAsync(
            new List<LabelRow>
            {
                new() { Code = "A", Amount = 7, BusinessType = 1, Enabled = true, Gender = 0, Status = 0 }
            },
            "样例");

        using var workbook = ExcelTestSupport.Open(bytes);
        var row = workbook.GetSheetAt(0).GetRow(1)!;

        Assert.Equal(CellType.String, row.GetCell(2).CellType);
        Assert.Equal("新增", row.GetCell(2).StringCellValue);
        // 布尔列同样走文本（"0=正常,1=停用" 里没有 true/false 键，回退原值 True 亦可接受，只要求不再是布尔单元格）
        Assert.Equal(CellType.String, row.GetCell(3).CellType);
        // 数值列未声明标签时保持数值（回归：避免"一刀切全文本"）
        Assert.Equal(CellType.Numeric, row.GetCell(1).CellType);
        Assert.Equal(7, row.GetCell(1).NumericCellValue);
    }

    [Fact]
    public async Task 声明字典的数值列应输出字典标签()
    {
        var dict = ExcelTestSupport.DictStub(new()
        {
            ["sys_user_gender"] = new Dictionary<string, string> { ["0"] = "男", ["1"] = "女" },
            ["sys_normal_disable"] = new Dictionary<string, string> { ["0"] = "正常", ["1"] = "停用" }
        });

        var bytes = await ExcelTestSupport.CreateExporter(dict).ExportAsync(
            new List<LabelRow> { new() { Code = "A", Gender = 1, Status = 0 } }, "样例");

        using var workbook = ExcelTestSupport.Open(bytes);
        var row = workbook.GetSheetAt(0).GetRow(1)!;

        Assert.Equal("女", row.GetCell(4).StringCellValue);
        Assert.Equal("正常", row.GetCell(5).StringCellValue);
    }

    [Fact]
    public async Task 字典未命中的数值列应回退原值文本()
    {
        var bytes = await ExcelTestSupport.CreateExporter().ExportAsync(
            new List<LabelRow> { new() { Code = "A", Gender = 0, Status = 0 } }, "样例");

        using var workbook = ExcelTestSupport.Open(bytes);
        var row = workbook.GetSheetAt(0).GetRow(1)!;

        Assert.Equal(CellType.String, row.GetCell(4).CellType);
        Assert.Equal("0", row.GetCell(4).StringCellValue);
    }

    [Fact]
    public async Task 每个字典类型每次导出只解析一次()
    {
        var dict = ExcelTestSupport.DictStub();
        var rows = Enumerable.Range(0, 50)
            .Select(i => new LabelRow { Code = $"A{i}", Gender = 0, Status = 0 })
            .ToList();

        await ExcelTestSupport.CreateExporter(dict).ExportAsync(rows, "样例");

        await dict.Received(1).GetAllDictAsync("sys_user_gender", Arg.Any<CancellationToken>());
        await dict.Received(1).GetAllDictAsync("sys_normal_disable", Arg.Any<CancellationToken>());
        // 逐单元格查询路径必须彻底消失
        await dict.DidNotReceive().GetDictLabelAsync(Arg.Any<string>(), Arg.Any<string?>(),
            Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 雪花主键应写文本避免精度截断()
    {
        const long snowflake = 1761400000000019952L;
        var bytes = await ExcelTestSupport.CreateExporter().ExportAsync(
            new List<PrecisionRow> { new() { Id = snowflake, Small = 7 } }, "样例");

        using var workbook = ExcelTestSupport.Open(bytes);
        var row = workbook.GetSheetAt(0).GetRow(1)!;

        Assert.Equal(CellType.String, row.GetCell(0).CellType);
        Assert.Equal("1761400000000019952", row.GetCell(0).StringCellValue);
        Assert.Equal(CellType.Numeric, row.GetCell(1).CellType);
    }

    [Fact]
    public async Task 日期列应按声明格式设置单元格样式()
    {
        var moment = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var bytes = await ExcelTestSupport.CreateExporter().ExportAsync(
            new List<PrecisionRow> { new() { Day = moment, Moment = moment } }, "样例");

        using var workbook = ExcelTestSupport.Open(bytes);
        var row = workbook.GetSheetAt(0).GetRow(1)!;

        Assert.Equal(CellType.Numeric, row.GetCell(2).CellType);
        var dayFormat = ExcelTestSupport.DataFormatOf(workbook, row.GetCell(2));
        Assert.Contains("yyyy", dayFormat);
        Assert.DoesNotContain("h", dayFormat);

        Assert.Equal(CellType.Numeric, row.GetCell(3).CellType);
        var momentFormat = ExcelTestSupport.DataFormatOf(workbook, row.GetCell(3));
        Assert.Contains("yyyy", momentFormat);
        Assert.Contains("hh:mm:ss", momentFormat);
    }

    [Fact]
    public async Task 不受支持的日期格式应退化为文本()
    {
        var moment = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var bytes = await ExcelTestSupport.CreateExporter().ExportAsync(
            new List<PrecisionRow> { new() { Unsupported = moment } }, "样例");

        using var workbook = ExcelTestSupport.Open(bytes);
        var cell = workbook.GetSheetAt(0).GetRow(1)!.GetCell(4);

        Assert.Equal(CellType.String, cell.CellType);
        Assert.Contains("2026", cell.StringCellValue);
    }

    [Fact]
    public async Task 时刻列按展示时区换算而日历日期不换算()
    {
        var utc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var bytes = await ExcelTestSupport.CreateExporter(timeZone: "Asia/Shanghai").ExportAsync(
            new List<PrecisionRow> { new() { Moment = utc, Calendar = utc } }, "样例");

        using var workbook = ExcelTestSupport.Open(bytes);
        var row = workbook.GetSheetAt(0).GetRow(1)!;

        // 时刻：UTC 03:04 → 展示时区 11:04
        Assert.Equal(new DateTime(2026, 1, 2, 11, 4, 5), row.GetCell(3).DateCellValue);
        // 日历日期：原样保留
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5), row.GetCell(5).DateCellValue);
    }

    [Fact]
    public async Task 导出超过行数上限应抛出业务异常()
    {
        var exporter = ExcelTestSupport.CreateExporter(options: new ExcelOptions { MaxExportRows = 2 });

        var ex = await Assert.ThrowsAsync<ServiceException>(() => exporter.ExportAsync(
            new List<LabelRow> { new() { Code = "A" }, new() { Code = "B" }, new() { Code = "C" } }, "样例"));

        Assert.Contains("超过单次上限", ex.Message);
    }

    [Fact]
    public async Task 导出应在边界值允许()
    {
        var exporter = ExcelTestSupport.CreateExporter(options: new ExcelOptions { MaxExportRows = 2 });
        var bytes = await exporter.ExportAsync(
            new List<LabelRow> { new() { Code = "A" }, new() { Code = "B" } }, "样例");
        Assert.NotEmpty(bytes);
    }

    [Theory]
    [InlineData("a/b:c*d?e[f]", "a_b_c_d_e_f_")]
    [InlineData("  正常名称  ", "正常名称")]
    [InlineData("", "Sheet1")]
    public async Task 工作表名应被净化(string sheetName, string expected)
    {
        var bytes = await ExcelTestSupport.CreateExporter().ExportAsync(
            new List<LabelRow> { new() { Code = "A" } }, sheetName);

        using var workbook = ExcelTestSupport.Open(bytes);
        Assert.Equal(expected, workbook.GetSheetName(0));
    }

    [Fact]
    public async Task 超长工作表名应截断到三十一字符()
    {
        var bytes = await ExcelTestSupport.CreateExporter().ExportAsync(
            new List<LabelRow> { new() { Code = "A" } },
            "这是一个明显超过三十一个字符限制的很长很长的工作表名称需要被截断");

        using var workbook = ExcelTestSupport.Open(bytes);
        Assert.Equal(31, workbook.GetSheetName(0).Length);
    }

    [Fact]
    public async Task 表头应按声明顺序且带冻结与自动筛选()
    {
        var bytes = await ExcelTestSupport.CreateExporter().ExportAsync(
            new List<LabelRow> { new() { Code = "A" } }, "样例");

        using var workbook = ExcelTestSupport.Open(bytes);
        var sheet = workbook.GetSheetAt(0);
        var header = sheet.GetRow(0);

        Assert.Equal(["编码", "数量", "操作类型", "状态", "性别", "未声明字典的数值"],
            Enumerable.Range(0, 6).Select(i => header.GetCell(i).StringCellValue).ToArray());
        Assert.Equal(20f, header.HeightInPoints);
        Assert.True(sheet.GetColumnWidth(0) > 0);

        // 冻结首行与自动筛选：直接校验工作表 XML（跨 NPOI 版本稳定）
        var xml = ExcelTestSupport.WorksheetXml(bytes);
        Assert.Contains("<pane", xml);
        Assert.Contains("<autoFilter", xml);
    }

    [Fact]
    public async Task 空值单元格应写空串且不抛异常()
    {
        var bytes = await ExcelTestSupport.CreateExporter().ExportAsync(
            new List<LabelRow> { new() { Code = null, Amount = null } }, "样例");

        using var workbook = ExcelTestSupport.Open(bytes);
        var row = workbook.GetSheetAt(0).GetRow(1)!;

        Assert.Equal(string.Empty, row.GetCell(0).StringCellValue);
    }

    [Fact]
    public async Task 未声明列应抛出明确异常()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ExcelTestSupport.CreateExporter().ExportAsync(new List<NoColumnRow> { new() }, "样例"));

        Assert.Contains("未声明任何 [ExcelColumn] 列", ex.Message);
    }

    private sealed class NoColumnRow
    {
        public string? Name { get; set; }
    }
}
