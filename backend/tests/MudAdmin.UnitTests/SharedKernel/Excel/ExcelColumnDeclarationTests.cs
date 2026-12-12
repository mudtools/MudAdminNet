using System.Reflection;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.UnitTests.SharedKernel.Excel;

/// <summary>
/// [ExcelColumn] 声明规范门禁（核心契约程序集）：
/// Order 必须声明且 &gt; 0、同类型内 Order/Name 唯一、Name 非空。
/// 模块程序集（Workflow）的同类门禁在 Modules.Workflow.Tests 内，随模块走。
/// </summary>
public class ExcelColumnDeclarationTests
{
    public static IEnumerable<object[]> CoreTypes()
        => typeof(SysUserExportVo).Assembly
            .GetTypes()
            .Where(a => a.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Any(p => p.GetCustomAttribute<ExcelColumnAttribute>() is not null))
            .Select(a => new object[] { a });

    [Theory]
    [MemberData(nameof(CoreTypes))]
    public void 列声明应规范(Type type)
    {
        var columns = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => (Property: p, Attribute: p.GetCustomAttribute<ExcelColumnAttribute>()))
            .Where(a => a.Attribute is not null)
            .Select(a => (a.Property.Name, Attribute: a.Attribute!))
            .ToList();

        foreach (var (propertyName, attribute) in columns)
        {
            Assert.False(string.IsNullOrWhiteSpace(attribute.Name), $"{type.Name}.{propertyName} 的列名不能为空");
            Assert.True(attribute.Order > 0, $"{type.Name}.{propertyName} 必须声明 Order 且大于 0");
        }

        var duplicatedOrder = columns.GroupBy(a => a.Attribute.Order).Where(a => a.Count() > 1).ToList();
        Assert.True(duplicatedOrder.Count == 0,
            $"{type.Name} 存在重复 Order：{string.Join(",", duplicatedOrder.Select(a => a.Key))}");

        var duplicatedName = columns.GroupBy(a => a.Attribute.Name).Where(a => a.Count() > 1).ToList();
        Assert.True(duplicatedName.Count == 0,
            $"{type.Name} 存在重复列名：{string.Join(",", duplicatedName.Select(a => a.Key))}");
    }

    [Fact]
    public void 未声明Order的列应排在最后()
    {
        var names = MudAdmin.Documents.Excel.ExcelColumnMap.Of<MixedOrderRow>()
            .Select(a => a.Attribute.Name)
            .ToArray();

        Assert.Equal(["有顺序", "未声明"], names);
    }

    private sealed class MixedOrderRow
    {
        [ExcelColumn("有顺序", Order = 1)]
        public string? Ordered { get; set; }

        [ExcelColumn("未声明")]
        public string? Unordered { get; set; }
    }
}
