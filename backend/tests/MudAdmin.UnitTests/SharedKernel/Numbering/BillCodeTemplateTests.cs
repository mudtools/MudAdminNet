using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.UnitTests.SharedKernel.Numbering;

/// <summary>模板 DSL：渲染、校验、解析往返与边界（纯领域，无数据库）。</summary>
public class BillCodeTemplateTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 2, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    private static BillCodeTemplate DailyTemplate() => BillCodeTemplate.Build(
    [
        new BillCodeSegment { Kind = "literal", Value = "QJ-" },
        new BillCodeSegment { Kind = "date", Format = "yyyyMMdd" },
        new BillCodeSegment { Kind = "literal", Value = "-" },
        new BillCodeSegment { Kind = "field", Variable = "deptCode", MaxLength = 8, Case = "upper" },
        new BillCodeSegment { Kind = "literal", Value = "-" },
        new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "daily" }
    ]);

    [Fact]
    public void 典型模板按顺序渲染并按规则时区取日期()
    {
        var template = DailyTemplate();
        var code = template.Render(1, new Dictionary<string, string?> { ["deptCode"] = "rd" }, Now, Utc);
        Assert.Equal("QJ-20261124-RD-0001", code);
        Assert.Equal("20261124", template.ResolvePeriod(Now, Utc));
        Assert.True(template.HasSerial);
        Assert.Equal(4, template.SerialWidth);
        Assert.Equal(1, template.Start);
    }

    [Fact]
    public void 字段缺失时取号直接失败而不静默清洗()
    {
        var template = DailyTemplate();
        var ex = Assert.Throws<DomainException>(() => template.Render(1, null, Now, Utc));
        Assert.Contains("deptCode", ex.Message);
    }

    [Fact]
    public void 预览缺失字段以占位符回传缺失清单()
    {
        var template = DailyTemplate();
        var missing = new List<string>();
        var code = template.Render(1, null, Now, Utc, allowMissingVariables: true, missingVariables: missing);
        Assert.Equal("QJ-20261124-[deptCode]-0001", code);
        Assert.Equal(["deptCode"], missing);
    }

    [Fact]
    public void 字段值包含非法字符应失败()
    {
        var template = DailyTemplate();
        var ex = Assert.Throws<DomainException>(() =>
            template.Render(1, new Dictionary<string, string?> { ["deptCode"] = "研发" }, Now, Utc));
        Assert.Contains("非法字符", ex.Message);
    }

    [Fact]
    public void 流水超上限渲染失败()
    {
        var template = BillCodeTemplate.Build(
        [
            new BillCodeSegment { Kind = "literal", Value = "NO" },
            new BillCodeSegment { Kind = "serial", Width = 1, Start = 1, Step = 1, Reset = "none" }
        ]);
        Assert.Equal(9, template.MaxSerial);
        Assert.Throws<DomainException>(() => template.Render(10, null, Now, Utc));
    }

    [Fact]
    public void 唯一规则必须有流水且禁止随机段()
    {
        var noSerial = BillCodeTemplate.Build(
        [
            new BillCodeSegment { Kind = "date", Format = "yyyyMMdd" },
            new BillCodeSegment { Kind = "uuid" }
        ]);
        Assert.Throws<DomainException>(() => noSerial.ValidateUnique(true));

        var random = BillCodeTemplate.Build(
        [
            new BillCodeSegment { Kind = "random", Length = 6, Charset = "alnum" },
            new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "none" }
        ]);
        Assert.Throws<DomainException>(() => random.ValidateUnique(true));
        random.ValidateUnique(false);
    }

    [Fact]
    public void 模板必须至少包含一个动态段()
    {
        Assert.Throws<DomainException>(() => BillCodeTemplate.Build(
            [new BillCodeSegment { Kind = "literal", Value = "ONLY" }]));
    }

    [Fact]
    public void JSON解析拒绝未知字段与未知类型()
    {
        Assert.Throws<DomainException>(() => BillCodeTemplate.Parse(
            """[{"kind":"literal","value":"A","unknown":1}]"""));
        Assert.Throws<DomainException>(() => BillCodeTemplate.Parse(
            """[{"kind":"nope"}]"""));
    }

    [Fact]
    public void JSON往返保持规范化语义()
    {
        var template = DailyTemplate();
        var parsed = BillCodeTemplate.Parse(template.ToJson());
        Assert.Equal(template.Segments.Count, parsed.Segments.Count);
        Assert.Equal(template.SerialWidth, parsed.SerialWidth);
        Assert.Equal(template.Start, parsed.Start);
        Assert.Equal(template.SerialReset, parsed.SerialReset);
        Assert.Equal(template.ToJson(), parsed.ToJson());
    }

    [Fact]
    public void 最坏长度超过上限时构建失败()
    {
        var segments = new List<BillCodeSegment>
        {
            new() { Kind = "literal", Value = new string('A', 50) },
            new() { Kind = "serial", Width = 18, Start = 1, Step = 1, Reset = "none" }
        };
        var ex = Assert.Throws<DomainException>(() => BillCodeTemplate.Build(segments));
        Assert.Contains("64", ex.Message);
    }

    [Fact]
    public void 日期格式白名单与起始值位数校验()
    {
        Assert.Throws<DomainException>(() => BillCodeTemplate.Build(
        [
            new BillCodeSegment { Kind = "date", Format = "yyyy-MM-dd" },
            new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "none" }
        ]));
        Assert.Throws<DomainException>(() => BillCodeTemplate.Build(
            [new BillCodeSegment { Kind = "serial", Width = 3, Start = 1000, Step = 1, Reset = "none" }]));
    }

    [Fact]
    public void 最宽流水上限为十八位全九()
    {
        var template = BillCodeTemplate.Build(
            [new BillCodeSegment { Kind = "serial", Width = 18, Start = 1, Step = 1, Reset = "none" }]);
        Assert.Equal(999_999_999_999_999_999L, template.MaxSerial);
    }

    [Fact]
    public void 字段段按大小写模式转换()
    {
        var template = BillCodeTemplate.Build(
        [
            new BillCodeSegment { Kind = "field", Variable = "dept", MaxLength = 8, Case = "lower" },
            new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "none" }
        ]);
        var code = template.Render(1, new Dictionary<string, string?> { ["dept"] = "Rd" }, Now, Utc);
        Assert.Equal("rd0001", code);
    }

    [Fact]
    public void 周期解析支持日月年()
    {
        var now = new DateTimeOffset(2026, 11, 24, 23, 30, 0, TimeSpan.Zero);
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        Assert.Equal("20261125", BillCodeTemplate.Build(
        [
            new BillCodeSegment { Kind = "date", Format = "yyyyMMdd" },
            new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "daily" }
        ]).ResolvePeriod(now, zone));
        Assert.Equal("202611", BillCodeTemplate.Build(
        [
            new BillCodeSegment { Kind = "date", Format = "yyyyMMdd" },
            new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "monthly" }
        ]).ResolvePeriod(now, zone));
        Assert.Equal("2026", BillCodeTemplate.Build(
        [
            new BillCodeSegment { Kind = "date", Format = "yyyyMMdd" },
            new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "yearly" }
        ]).ResolvePeriod(now, zone));
    }
}
