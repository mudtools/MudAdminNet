using System.Text.Json;

using RuoYi.Modules.Workflow.Application;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Modules.Workflow.Tests;

/// <summary>
/// 共享控件清单（docs/contracts/workflow-form-controls.json）锁定服务端白名单：
/// 避免 C#/TS 两份白名单再次手抄漂移（I-05/I-20）。
/// </summary>
public sealed class FormControlManifestTests
{
    [Fact]
    public void 服务端白名单与清单开放类型一致()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var openTypes = document.RootElement.GetProperty("controls").EnumerateArray()
            .Where(control => control.GetProperty("open").GetBoolean())
            .SelectMany(control => control.GetProperty("types").EnumerateArray())
            .Select(type => type.GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(openTypes.OrderBy(type => type),
            WorkflowFormRuleValidator.AllowedControlTypes.OrderBy(type => type));
    }

    [Fact]
    public void 清单开放类型的最小规则均可保存()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath()));
        var openTypes = document.RootElement.GetProperty("controls").EnumerateArray()
            .Where(control => control.GetProperty("open").GetBoolean())
            .SelectMany(control => control.GetProperty("types").EnumerateArray())
            .Select(type => type.GetString()!)
            .Distinct(StringComparer.Ordinal);

        foreach (var type in openTypes)
        {
            WorkflowFormRuleValidator.ValidateSchema(Envelope(
                $"[{{\"type\":\"{type}\",\"field\":\"sampleField\"}}]"));
        }
    }

    [Fact]
    public void 上传与子表单类型仍被拒绝()
    {
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"upload\",\"field\":\"file\"}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"subForm\",\"field\":\"sub\"}]")));
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"html\",\"field\":\"raw\"}]")));
    }

    [Fact]
    public void 展示型控件允许纯文本子节点()
    {
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"aDivider\",\"children\":[\"分割线\"]}]"));
        WorkflowFormRuleValidator.ValidateSchema(Envelope(
            "[{\"type\":\"div\",\"native\":true,\"wrap\":{\"show\":false},\"children\":[\"文字\"]}]"));
    }

    [Fact]
    public void 日期时间提交必须为字符串()
    {
        const string form =
            "{\"schemaVersion\":1,\"engine\":\"form-create\",\"rule\":[" +
            "{\"type\":\"datePicker\",\"field\":\"day\",\"props\":{\"valueFormat\":\"YYYY-MM-DD\"}}]}";

        WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["day"] = "2026-11-23" });
        Assert.Throws<DomainException>(() => WorkflowFormRuleValidator.ValidateData(form,
            new Dictionary<string, object?> { ["day"] = 20261123 }));
    }

    private static string Envelope(string rule) =>
        $"{{\"schemaVersion\":1,\"engine\":\"form-create\",\"engineVersion\":\"3.3.6\",\"rule\":{rule},\"option\":{{}}}}";

    private static string ManifestPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "docs", "contracts", "workflow-form-controls.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("未找到 docs/contracts/workflow-form-controls.json");
    }
}
