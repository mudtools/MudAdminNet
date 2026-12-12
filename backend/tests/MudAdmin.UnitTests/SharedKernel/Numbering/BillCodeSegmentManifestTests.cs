using System.Text.Json;

using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.UnitTests.SharedKernel.Numbering;

/// <summary>
/// 共享分段契约（docs/contracts/bill-code-segments.json）锁定 SharedKernel 白名单与上限：
/// 前端分段编辑器与后端校验同源，避免两端各写一套词表而漂移。
/// </summary>
public sealed class BillCodeSegmentManifestTests
{
    [Fact]
    public void 分段类型顺序与后端一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var kinds = document.RootElement.GetProperty("kinds").EnumerateArray()
            .Select(kind => kind.GetProperty("kind").GetString()!)
            .ToArray();

        Assert.Equal(BillCodeTemplate.SegmentKinds, kinds);
    }

    [Fact]
    public void 取值白名单与后端一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var enums = document.RootElement.GetProperty("enums");

        Assert.Equal(BillCodeTemplate.DateFormats, ReadStrings(enums, "dateFormats"));
        Assert.Equal(BillCodeTemplate.ResetPeriods, ReadStrings(enums, "resetPeriods"));
        Assert.Equal(BillCodeTemplate.SegmentCases, ReadStrings(enums, "cases"));
        Assert.Equal(BillCodeTemplate.SegmentCharsets, ReadStrings(enums, "charsets"));
    }

    [Fact]
    public void 模板上限与后端常量一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var limits = document.RootElement.GetProperty("limits");

        Assert.Equal(BillCodeTemplate.MaxSegments, limits.GetProperty("maxSegments").GetInt32());
        Assert.Equal(BillCodeTemplate.MaxRenderedLength, limits.GetProperty("maxRenderedLength").GetInt32());
        Assert.Equal(BillCodeTemplate.MaxLiteralLength, limits.GetProperty("maxLiteralLength").GetInt32());
        Assert.Equal(BillCodeTemplate.MaxFieldLength, limits.GetProperty("maxFieldLength").GetInt32());
        Assert.Equal(BillCodeTemplate.DefaultFieldLength, limits.GetProperty("defaultFieldLength").GetInt32());
        Assert.Equal(BillCodeTemplate.MinRandomLength, limits.GetProperty("minRandomLength").GetInt32());
        Assert.Equal(BillCodeTemplate.MaxRandomLength, limits.GetProperty("maxRandomLength").GetInt32());
        Assert.Equal(BillCodeTemplate.MaxSerialWidth, limits.GetProperty("maxSerialWidth").GetInt32());
    }

    [Fact]
    public void 各分段的字段白名单与清单一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var kinds = document.RootElement.GetProperty("kinds").EnumerateArray()
            .Select(kind => (Kind: kind.GetProperty("kind").GetString()!,
                Fields: ReadStrings(kind, "fields")))
            .ToArray();
        var allFields = kinds.SelectMany(kind => kind.Fields).Distinct(StringComparer.Ordinal).ToArray();

        foreach (var (kind, fields) in kinds)
        {
            foreach (var field in fields)
            {
                // 清单声明的字段必须被后端接受
                _ = BillCodeTemplate.Build(WithCompanion(With(kind, field)));
            }
            foreach (var field in allFields.Except(fields, StringComparer.Ordinal))
            {
                // 未声明字段必须被后端拒绝（各分段只认自己的字段）
                Assert.Throws<DomainException>(() => BillCodeTemplate.Build(WithCompanion(With(kind, field))));
            }
        }
    }

    /// <summary>模板要求至少一个动态分段：追加一个与被测段不冲突的合法段</summary>
    private static IReadOnlyList<BillCodeSegment> WithCompanion(BillCodeSegment probe)
        => probe.Kind == "serial"
            ? [probe, new BillCodeSegment { Kind = "date", Format = "yyyyMMdd" }]
            : [probe, new BillCodeSegment { Kind = "serial", Width = 4 }];

    private static string[] ReadStrings(JsonElement element, string property)
        => element.GetProperty(property).EnumerateArray().Select(item => item.GetString()!).ToArray();

    /// <summary>按 kind 的合法基值叠加单个字段，用于探测字段白名单</summary>
    private static BillCodeSegment With(string kind, string field)
    {
        string? value = null, format = null, variable = null, caseMode = null, reset = null, charset = null;
        int? maxLength = null, width = null, step = null, length = null;
        long? start = null;

        switch (field)
        {
            case "value": value = "A"; break;
            case "format": format = "yyyyMMdd"; break;
            case "variable": variable = "dept"; break;
            case "maxLength": maxLength = 8; break;
            case "case": caseMode = "upper"; break;
            case "width": width = 4; break;
            case "start": start = 1; break;
            case "step": step = 1; break;
            case "reset": reset = "none"; break;
            case "length": length = 6; break;
            case "charset": charset = "alnum"; break;
            default: throw new ArgumentOutOfRangeException(nameof(field), field, "未知字段");
        }

        // 基值保证该 kind 自身必填项可用，探测结果只取决于被测字段是否在白名单内
        switch (kind)
        {
            case "literal": value ??= "A"; break;
            case "date": format ??= "yyyyMMdd"; break;
            case "field": variable ??= "dept"; break;
            case "serial": width ??= 4; break;
            case "random": length ??= 6; break;
        }

        return new BillCodeSegment
        {
            Kind = kind,
            Value = value,
            Format = format,
            Variable = variable,
            MaxLength = maxLength,
            Case = caseMode,
            Width = width,
            Start = start,
            Step = step,
            Reset = reset,
            Length = length,
            Charset = charset
        };
    }

    private static string ManifestPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "docs", "contracts", "bill-code-segments.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("未找到 docs/contracts/bill-code-segments.json");
    }
}
