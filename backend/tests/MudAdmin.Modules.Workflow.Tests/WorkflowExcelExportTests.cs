using System.Reflection;

using Microsoft.Extensions.Options;

using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

using NSubstitute;

using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Documents.Excel;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 模块侧 Excel 导出回归：请假单的 [CalendarDate] 列不参与时区换算、字典列输出标签，
/// 以及模块程序集的 [ExcelColumn] 声明规范（该类门禁随模块走）。
/// </summary>
public class WorkflowExcelExportTests
{
    private static ExcelExporter Exporter(IDictService dict)
        => new(dict,
            Options.Create(new DisplayOptions { TimeZone = "Asia/Shanghai" }),
            Options.Create(new ExcelOptions()));

    private static IDictService Dict()
    {
        var dict = Substitute.For<IDictService>();
        dict.GetAllDictAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<string>(0) switch
            {
                "leave_type" => new Dictionary<string, string> { ["annual"] = "年假" },
                "wf_business_status" => new Dictionary<string, string> { ["draft"] = "草稿" },
                _ => new Dictionary<string, string>()
            });
        return dict;
    }

    [Fact]
    public async Task 请假导出_日历日期不倒时区且字典列出标签()
    {
        var utc = new DateTime(2026, 11, 20, 1, 0, 0, DateTimeKind.Utc);
        var bytes = await Exporter(Dict()).ExportAsync(new List<TestLeaveVo>
        {
            new()
            {
                Id = 1761400000000019952L,
                ApplyCode = "L-1",
                LeaveType = "annual",
                StartDate = utc,
                EndDate = utc,
                LeaveDays = 2,
                Status = "draft",
                CreateTime = utc
            }
        }, "请假");

        using var workbook = WorkbookFactory.Create(new MemoryStream(bytes));
        var row = workbook.GetSheetAt(0).GetRow(1)!;

        // 开始时间（[CalendarDate]）：原样 01:00，不 +8
        Assert.Equal(new DateTime(2026, 11, 20, 1, 0, 0), row.GetCell(3).DateCellValue);
        // 创建时间（时刻）：UTC 01:00 → 展示时区 09:00
        Assert.Equal(new DateTime(2026, 11, 20, 9, 0, 0), row.GetCell(8).DateCellValue);
        // 字典列标签
        Assert.Equal("年假", row.GetCell(2).StringCellValue);
        Assert.Equal("草稿", row.GetCell(7).StringCellValue);
        // 雪花主键写文本
        Assert.Equal("1761400000000019952", row.GetCell(0).StringCellValue);
    }

    [Fact]
    public async Task 动态导出_表头顺序与单元格类型保持()
    {
        var utc = new DateTime(2026, 11, 20, 1, 0, 0, DateTimeKind.Utc);
        var bytes = await Exporter(Dict()).ExportDynamicAsync(
            ["业务单号", "金额", "数量", "是否", "提交时间"],
            new List<IReadOnlyList<object?>>
            {
                new List<object?> { "f_demo-1", 12.5d, 3L, "是", utc }
            }, "单据数据");

        using var workbook = WorkbookFactory.Create(new MemoryStream(bytes));
        var sheet = workbook.GetSheetAt(0);
        var header = sheet.GetRow(0)!;
        Assert.Equal("业务单号", header.GetCell(0).StringCellValue);
        Assert.Equal("提交时间", header.GetCell(4).StringCellValue);

        var row = sheet.GetRow(1)!;
        Assert.Equal("f_demo-1", row.GetCell(0).StringCellValue);
        Assert.Equal(12.5d, row.GetCell(1).NumericCellValue);
        Assert.Equal(3d, row.GetCell(2).NumericCellValue);
        Assert.Equal("是", row.GetCell(3).StringCellValue);
        // 时刻按展示时区（Asia/Shanghai）+8 写文本
        Assert.Equal("2026-11-20 09:00:00", row.GetCell(4).StringCellValue);
    }

    [Fact]
    public void 模块列声明应规范()
    {
        var types = typeof(TestLeaveVo).Assembly.GetTypes()
            .Where(a => a.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Any(p => p.GetCustomAttribute<ExcelColumnAttribute>() is not null))
            .ToList();

        Assert.NotEmpty(types);
        foreach (var type in types)
        {
            var columns = new List<(string PropertyName, ExcelColumnAttribute Attribute)>();
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var attribute = property.GetCustomAttribute<ExcelColumnAttribute>();
                if (attribute is not null)
                {
                    columns.Add((property.Name, attribute));
                }
            }

            foreach (var column in columns)
            {
                Assert.False(string.IsNullOrWhiteSpace(column.Attribute.Name),
                    $"{type.Name}.{column.PropertyName} 列名不能为空");
                Assert.True(column.Attribute.Order > 0,
                    $"{type.Name}.{column.PropertyName} 必须声明 Order 且大于 0");
            }

            Assert.Equal(columns.Count, columns.Select(a => a.Attribute.Order).Distinct().Count());
            Assert.Equal(columns.Count, columns.Select(a => a.Attribute.Name).Distinct().Count());
        }
    }
}
