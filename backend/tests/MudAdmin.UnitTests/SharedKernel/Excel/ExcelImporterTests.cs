using NPOI.SS.UserModel;

using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.SharedKernel.Excel;

/// <summary>导入链路：空白行判定、必填校验、类型矩阵、体积/行数闸门、公式读取。</summary>
public class ExcelImporterTests
{
    private sealed class Row
    {
        [ExcelColumn("编码", Order = 1, Required = true)]
        public string? Code { get; set; }

        [ExcelColumn("数量", Order = 2, Required = true)]
        public int? Amount { get; set; }

        [ExcelColumn("备注", Order = 3)]
        public string? Remark { get; set; }
    }

    private sealed class TypedRow
    {
        [ExcelColumn("标识", Order = 1)]
        public Guid Id { get; set; }

        [ExcelColumn("日期", Order = 2)]
        public DateOnly Day { get; set; }

        [ExcelColumn("模式", Order = 3)]
        public DayOfWeek Mode { get; set; }

        [ExcelColumn("大数", Order = 4)]
        public long Big { get; set; }

        [ExcelColumn("开关", Order = 5)]
        public bool Switch { get; set; }
    }

    private static readonly string[] RowHeaders = ["编码", "数量", "备注"];

    [Fact]
    public void 整行空白应静默跳过()
    {
        var bytes = ExcelTestSupport.Build(RowHeaders,
            r =>
            {
                r.CreateCell(0).SetCellValue("A");
                r.CreateCell(1).SetCellValue(1);
            },
            _ => { },
            r => r.CreateCell(0).SetCellValue("   "),
            r =>
            {
                r.CreateCell(0).SetCellValue("C");
                r.CreateCell(1).SetCellValue(3);
            });

        var result = ExcelTestSupport.CreateImporter().Import<Row>(new MemoryStream(bytes));

        // 空白行既不入结果集，也不计入错误（"删数据行留空行"场景不产生噪声）
        Assert.Equal(2, result.Rows.Count);
        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Total);
        Assert.Equal("C", result.Rows[1].Code);
    }

    [Fact]
    public void 必填列为空应记录行级错误并跳过该行()
    {
        var bytes = ExcelTestSupport.Build(RowHeaders, r => r.CreateCell(2).SetCellValue("只有备注"));

        var result = ExcelTestSupport.CreateImporter().Import<Row>(new MemoryStream(bytes));

        Assert.Empty(result.Rows);
        Assert.Equal(2, result.Errors.Count);
        var error = result.Errors[0];
        Assert.Equal(2, error.RowNumber);
        Assert.Equal("编码", error.Column);
        Assert.Contains("必填", error.Message);
        Assert.Contains("第 2 行'编码'", error.ToString());
    }

    [Fact]
    public void 零与假不应被判为空()
    {
        var bytes = ExcelTestSupport.Build(RowHeaders,
            r =>
            {
                r.CreateCell(0).SetCellValue("A");
                r.CreateCell(1).SetCellValue(0);
            },
            r =>
            {
                r.CreateCell(0).SetCellValue("B");
                r.CreateCell(1).SetCellValue(0);
                r.CreateCell(2).SetCellValue(string.Empty);
            });

        var result = ExcelTestSupport.CreateImporter().Import<Row>(new MemoryStream(bytes));

        Assert.Equal(2, result.Rows.Count);
        Assert.Empty(result.Errors);
        Assert.Equal(0, result.Rows[0].Amount);
        Assert.Null(result.Rows[0].Remark);
    }

    [Fact]
    public void 缺少必填列应整体失败()
    {
        var bytes = ExcelTestSupport.HeaderOnly("备注");

        var ex = Assert.Throws<ServiceException>(() =>
            ExcelTestSupport.CreateImporter().Import<Row>(new MemoryStream(bytes)));

        Assert.Contains("缺少必填列", ex.Message);
    }

    [Fact]
    public void 超过行数上限应整体失败()
    {
        var bytes = ExcelTestSupport.Build(RowHeaders,
            Enumerable.Range(0, 4)
                .Select<int, Action<IRow>>(i => r =>
                {
                    r.CreateCell(0).SetCellValue($"A{i}");
                    r.CreateCell(1).SetCellValue(i);
                })
                .ToArray());

        var importer = ExcelTestSupport.CreateImporter(new ExcelOptions { MaxImportRows = 3 });
        var ex = Assert.Throws<ServiceException>(() => importer.Import<Row>(new MemoryStream(bytes)));

        Assert.Contains("不能超过 3 行", ex.Message);
    }

    [Fact]
    public void 行数等于上限应允许()
    {
        var bytes = ExcelTestSupport.Build(RowHeaders,
            Enumerable.Range(0, 3)
                .Select<int, Action<IRow>>(i => r =>
                {
                    r.CreateCell(0).SetCellValue($"A{i}");
                    r.CreateCell(1).SetCellValue(i);
                })
                .ToArray());

        var importer = ExcelTestSupport.CreateImporter(new ExcelOptions { MaxImportRows = 3 });
        var result = importer.Import<Row>(new MemoryStream(bytes));

        Assert.Equal(3, result.Rows.Count);
    }

    [Fact]
    public void 超过体积上限应整体失败()
    {
        var bytes = ExcelTestSupport.Build(RowHeaders,
            r =>
            {
                r.CreateCell(0).SetCellValue("A");
                r.CreateCell(1).SetCellValue(1);
            });

        var importer = ExcelTestSupport.CreateImporter(new ExcelOptions { MaxImportBytes = 16 });
        var ex = Assert.Throws<ServiceException>(() => importer.Import<Row>(new MemoryStream(bytes)));

        Assert.Contains("导入文件不能超过", ex.Message);
    }

    [Fact]
    public void 公式单元格应读取缓存结果()
    {
        using var workbook = new NPOI.XSSF.UserModel.XSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        var header = sheet.CreateRow(0);
        header.CreateCell(0).SetCellValue("编码");
        header.CreateCell(1).SetCellValue("数量");
        var row = sheet.CreateRow(1);
        row.CreateCell(0).SetCellValue("A");
        var formula = row.CreateCell(1);
        formula.SetCellFormula("1+2");
        workbook.GetCreationHelper().CreateFormulaEvaluator().EvaluateFormulaCell(formula);

        var result = ExcelTestSupport.CreateImporter().Import<Row>(
            new MemoryStream(ExcelTestSupport.ToBytes(workbook)));

        Assert.Equal(3, Assert.Single(result.Rows).Amount);
    }

    [Theory]
    [InlineData("not-a-guid")]
    public void 非法标识应记录行级错误(string text)
    {
        var bytes = ExcelTestSupport.Build(["标识"], r => r.CreateCell(0).SetCellValue(text));

        var result = ExcelTestSupport.CreateImporter().Import<TypedRow>(new MemoryStream(bytes));

        Assert.Empty(result.Rows);
        Assert.Equal("标识", Assert.Single(result.Errors).Column);
    }

    [Fact]
    public void 日期类型不合法应记录行级错误()
    {
        var bytes = ExcelTestSupport.Build(["日期"], r => r.CreateCell(0).SetCellValue("2026/13/45"));

        var result = ExcelTestSupport.CreateImporter().Import<TypedRow>(new MemoryStream(bytes));

        Assert.Contains("数据格式不正确", Assert.Single(result.Errors).Message);
    }

    [Theory]
    [InlineData("Tuesday")]
    [InlineData("2")]
    public void 枚举可按名称或数值解析(string text)
    {
        var bytes = ExcelTestSupport.Build(["模式"], r => r.CreateCell(0).SetCellValue(text));

        var result = ExcelTestSupport.CreateImporter().Import<TypedRow>(new MemoryStream(bytes));

        Assert.Equal(DayOfWeek.Tuesday, Assert.Single(result.Rows).Mode);
    }

    [Fact]
    public void 非法枚举应记录行级错误()
    {
        var bytes = ExcelTestSupport.Build(["模式"], r => r.CreateCell(0).SetCellValue("星期八"));

        var result = ExcelTestSupport.CreateImporter().Import<TypedRow>(new MemoryStream(bytes));

        Assert.Contains("枚举", Assert.Single(result.Errors).Message);
    }

    [Fact]
    public void 长整型溢出应记录行级错误()
    {
        var bytes = ExcelTestSupport.Build(["大数"], r => r.CreateCell(0).SetCellValue("99999999999999999999"));

        var result = ExcelTestSupport.CreateImporter().Import<TypedRow>(new MemoryStream(bytes));

        Assert.Contains("数据格式不正确", Assert.Single(result.Errors).Message);
    }

    [Fact]
    public void 布尔非法值应记录行级错误()
    {
        var bytes = ExcelTestSupport.Build(["开关"], r => r.CreateCell(0).SetCellValue("也许"));

        var result = ExcelTestSupport.CreateImporter().Import<TypedRow>(new MemoryStream(bytes));

        Assert.Contains("布尔", Assert.Single(result.Errors).Message);
    }

    [Fact]
    public void 无法解析的文件应整体失败而非抛未捕获异常()
    {
        // 用户把图片/文本改后缀上传是常见误操作：必须是"文件级"业务失败，不能逃逸成 500
        using var garbage = new MemoryStream("这不是一个 Excel 文件"u8.ToArray());

        var ex = Assert.Throws<ServiceException>(() =>
            ExcelTestSupport.CreateImporter().Import<Row>(garbage));

        Assert.Contains("无法解析", ex.Message);
    }

    [Fact]
    public void HSSF公式单元格应读取缓存结果()
    {
        // HSSF 的 cell.ToString 返回公式文本（"SUM(B2:B3)"），必须按缓存结果读（E12）
        using var workbook = new NPOI.HSSF.UserModel.HSSFWorkbook();
        var sheet = workbook.CreateSheet("Sheet1");
        var header = sheet.CreateRow(0);
        header.CreateCell(0).SetCellValue("编码");
        header.CreateCell(1).SetCellValue("数量");
        sheet.CreateRow(1).CreateCell(1).SetCellValue(1);
        sheet.CreateRow(2).CreateCell(1).SetCellValue(2);
        var row = sheet.CreateRow(3);
        row.CreateCell(0).SetCellValue("A");
        var formula = row.CreateCell(1);
        formula.SetCellFormula("SUM(B2:B3)");
        workbook.GetCreationHelper().CreateFormulaEvaluator().EvaluateFormulaCell(formula);

        var result = ExcelTestSupport.CreateImporter().Import<Row>(
            new MemoryStream(ExcelTestSupport.ToBytes(workbook)));

        Assert.Equal(3, Assert.Single(result.Rows).Amount);
    }

    [Theory]
    [InlineData("4000000000", "uint")]
    [InlineData("18446744073709551615", "ulong")]
    [InlineData("65535", "ushort")]
    [InlineData("-128", "sbyte")]
    public void 无符号与小整数类型应按数值解析(string text, string column)
    {
        var bytes = ExcelTestSupport.Build(["无符号整数", "超大无符号", "无符号短整型", "小整数"],
            r => r.CreateCell(ColumnIndex(column)).SetCellValue(text));

        var result = ExcelTestSupport.CreateImporter().Import<UnsignedRow>(new MemoryStream(bytes));

        var row = Assert.Single(result.Rows);
        Assert.Empty(result.Errors);
        switch (column)
        {
            case "uint":
                Assert.Equal(4000000000u, row.UInt);
                break;
            case "ulong":
                Assert.Equal(18446744073709551615ul, row.ULong);
                break;
            case "ushort":
                Assert.Equal(65535, row.UShort);
                break;
            default:
                Assert.Equal(-128, row.SByte);
                break;
        }
    }

    private static int ColumnIndex(string column) => column switch
    {
        "uint" => 0,
        "ulong" => 1,
        "ushort" => 2,
        _ => 3
    };

    [Fact]
    public void 空表应返回空结果()
    {
        var bytes = ExcelTestSupport.HeaderOnly(RowHeaders);

        var result = ExcelTestSupport.CreateImporter().Import<Row>(new MemoryStream(bytes));

        Assert.Empty(result.Rows);
        Assert.Empty(result.Errors);
        Assert.Equal(0, result.Total);
    }

    [Fact]
    public void 未声明列应抛出明确异常()
    {
        var bytes = ExcelTestSupport.HeaderOnly("名称");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ExcelTestSupport.CreateImporter().Import<NoColumnRow>(new MemoryStream(bytes)));

        Assert.Contains("未声明任何 [ExcelColumn] 列", ex.Message);
    }

    [Fact]
    public void 同一行多个列错误不应重复计数总行数()
    {
        var bytes = ExcelTestSupport.Build(RowHeaders,
            r => r.CreateCell(2).SetCellValue("缺必填"),
            r =>
            {
                r.CreateCell(0).SetCellValue("A");
                r.CreateCell(1).SetCellValue(1);
            });

        var result = ExcelTestSupport.CreateImporter().Import<Row>(new MemoryStream(bytes));

        // 第 1 行两个必填列都缺失（2 条错误），第 2 行正常：Total 按行号去重应为 2
        Assert.Single(result.Rows);
        Assert.Equal(2, result.Errors.Count);
        Assert.Equal(2, result.Total);
    }

    private sealed class NoColumnRow
    {
        public string? Name { get; set; }
    }

    /// <summary>无符号/小整数类型矩阵（方案 显式支持列表）</summary>
    private sealed class UnsignedRow
    {
        [ExcelColumn("无符号整数", Order = 1)]
        public uint UInt { get; set; }

        [ExcelColumn("超大无符号", Order = 2)]
        public ulong ULong { get; set; }

        [ExcelColumn("无符号短整型", Order = 3)]
        public ushort UShort { get; set; }

        [ExcelColumn("小整数", Order = 4)]
        public sbyte SByte { get; set; }
    }
}
