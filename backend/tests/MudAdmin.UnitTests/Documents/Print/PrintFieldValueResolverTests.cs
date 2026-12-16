using System.Text.Json;

using MudAdmin.Api.Contracts.Documents.Print;
using MudAdmin.Documents.Print;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Documents.Print;

public sealed class PrintFieldValueResolverTests
{
    [Fact]
    public void 按点分路径与数组下标取值()
    {
        var data = new Dictionary<string, object?>
        {
            ["order"] = new Dictionary<string, object?>
            {
                ["no"] = "SO-001",
                ["items"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["name"] = "打印机" },
                    new Dictionary<string, object?> { ["name"] = "墨盒" },
                },
            },
        };
        var request = Request(data, new Dictionary<string, string>
        {
            ["orderNo"] = "order.no",
            ["itemName"] = "order.items[1].name",
        });

        var values = PrintFieldValueResolver.Resolve(request);

        Assert.Equal("SO-001", values["orderNo"]);
        Assert.Equal("墨盒", values["itemName"]);
    }

    [Fact]
    public void 支持JsonElement对象与数组取值并转换展示文本()
    {
        using var document = JsonDocument.Parse("""
            {
              "customer": {"name": "张三", "vip": true, "blocked": false, "note": null, "level": 3, "tags": ["A", "B"]}
            }
            """);
        var data = new Dictionary<string, object?> { ["doc"] = document.RootElement };
        var request = Request(data, new Dictionary<string, string>
        {
            ["name"] = "doc.customer.name",
            ["vip"] = "doc.customer.vip",
            ["blocked"] = "doc.customer.blocked",
            ["note"] = "doc.customer.note",
            ["level"] = "doc.customer.level",
            ["tag"] = "doc.customer.tags[1]",
        });

        var values = PrintFieldValueResolver.Resolve(request);

        Assert.Equal("张三", values["name"]);
        Assert.Equal("是", values["vip"]);
        Assert.Equal("否", values["blocked"]);
        Assert.Equal(string.Empty, values["note"]);
        Assert.Equal("3", values["level"]);
        Assert.Equal("B", values["tag"]);
    }

    [Fact]
    public void 路径缺失时渲染为空串()
    {
        var values = PrintFieldValueResolver.Resolve(Request(
            new Dictionary<string, object?> { ["a"] = 1 },
            new Dictionary<string, string> { ["missing"] = "a.b.c", ["outOfRange"] = "list[0]", ["x"] = "absent" }));

        Assert.Equal(string.Empty, values["missing"]);
        Assert.Equal(string.Empty, values["outOfRange"]);
        Assert.Equal(string.Empty, values["x"]);
    }

    [Fact]
    public void 非法占位符应拒绝()
    {
        var error = Assert.Throws<ServiceException>(() => PrintFieldValueResolver.Resolve(Request(
            new Dictionary<string, object?>(),
            new Dictionary<string, string> { [new string('a', PrintTemplatePath.MaxLength + 1)] = "a" })));

        Assert.Equal("字段映射包含非法占位符", error.Message);
    }

    [Fact]
    public void 非法路径应拒绝并带占位符名()
    {
        var error = Assert.Throws<ServiceException>(() => PrintFieldValueResolver.Resolve(Request(
            new Dictionary<string, object?>(),
            new Dictionary<string, string> { ["name"] = "a..b" })));

        Assert.Equal("字段映射[name]的数据路径非法", error.Message);
    }

    [Fact]
    public void 展示文本转换覆盖常见类型()
    {
        Assert.Equal("是", PrintFieldValueResolver.ToText(true));
        Assert.Equal("否", PrintFieldValueResolver.ToText(false));
        Assert.Equal(string.Empty, PrintFieldValueResolver.ToText(null));
        Assert.Equal("2026-02-03 04:05:06",
            PrintFieldValueResolver.ToText(new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Unspecified)));
        Assert.Equal("12.5", PrintFieldValueResolver.ToText(12.5d));
    }

    private static DocumentRenderRequest Request(IReadOnlyDictionary<string, object?> data,
        IReadOnlyDictionary<string, string> mapping)
        => new(PrintTemplateEngine.Html, [1], mapping, data);
}
