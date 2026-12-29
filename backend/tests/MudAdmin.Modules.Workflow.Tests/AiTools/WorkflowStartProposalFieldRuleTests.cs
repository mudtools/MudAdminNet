using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Ai;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 发起提案预检的字段规则（docs/需求说明-03-工作流.md）：
/// 可代填白名单、相对日期换算、枚举越界与取值归一。
/// </summary>
public sealed class WorkflowStartProposalFieldRuleTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 9, 30, 0, DateTimeKind.Unspecified);

    private static readonly int[] AllowedTagValues = [0, 1];
    private static readonly int[] DeniedTagValues = [0, 9];
    private static readonly string[] ExpectedTagTexts = ["0", "1"];

    private const string Schema = """
        {
          "rule": [
            { "type": "input", "field": "reason", "title": "事由", "validate": [{ "required": true }] },
            { "type": "inputNumber", "field": "amount", "title": "金额" },
            { "type": "switch", "field": "urgent", "title": "紧急" },
            { "type": "datePicker", "field": "day", "title": "日期" },
            { "type": "datePicker", "field": "moment", "title": "时刻", "props": { "type": "datetime" } },
            { "type": "radio", "field": "level", "title": "级别", "options": [ { "label": "L0", "value": 0 }, { "label": "L1", "value": 1 } ] },
            { "type": "checkbox", "field": "tags", "title": "标签", "props": { "multiple": true }, "options": [ { "label": "T0", "value": 0 }, { "label": "T1", "value": 1 } ] },
            { "type": "subForm", "field": "details", "title": "明细" },
            { "type": "upload", "field": "files", "title": "附件" }
          ]
        }
        """;

    private static WorkflowFieldDescriptor Field(string path)
        => WorkflowFormRuleValidator.ExtractFields(Schema).Single(item => item.Path == path);

    [Theory]
    [InlineData("reason")]
    [InlineData("amount")]
    [InlineData("urgent")]
    [InlineData("day")]
    [InlineData("moment")]
    [InlineData("level")]
    [InlineData("tags")]
    public void 白名单控件允许模型代填(string path)
        => Assert.True(WorkflowStartProposalFieldRule.IsDelegatable(Field(path)));

    [Theory]
    [InlineData("details")]
    [InlineData("files")]
    public void 复合与上传控件不允许代填(string path)
        => Assert.False(WorkflowStartProposalFieldRule.IsDelegatable(Field(path)));

    [Fact]
    public void 相对日期换算为绝对日期()
    {
        var day = Field("day");
        Assert.True(WorkflowStartProposalFieldRule.TryNormalize(day, "明天", Now, out var normalized, out _));
        Assert.Equal("2026-12-15", normalized);

        var moment = Field("moment");
        Assert.True(WorkflowStartProposalFieldRule.TryNormalize(moment, "3天后", Now, out var shifted, out _));
        Assert.Equal("2026-12-17T09:30:00", shifted);
    }

    [Fact]
    public void 数字与布尔按类型归一()
    {
        Assert.True(WorkflowStartProposalFieldRule.TryNormalize(Field("amount"), "12.5", Now,
            out var amount, out _));
        Assert.Equal(12.5m, amount);

        Assert.True(WorkflowStartProposalFieldRule.TryNormalize(Field("urgent"), true, Now,
            out var urgent, out _));
        Assert.Equal(true, urgent);
    }

    [Fact]
    public void 单选与多选必须落在选项范围内()
    {
        Assert.True(WorkflowStartProposalFieldRule.TryNormalize(Field("level"), 1, Now, out var level, out _));
        Assert.Equal("1", Convert.ToString(level, System.Globalization.CultureInfo.InvariantCulture));

        var denied = WorkflowStartProposalFieldRule.TryNormalize(Field("level"), 9, Now, out _, out var error);
        Assert.False(denied);
        Assert.Contains("级别", error, StringComparison.Ordinal);

        Assert.True(WorkflowStartProposalFieldRule.TryNormalize(Field("tags"), AllowedTagValues, Now,
            out var tags, out _));
        var tagValues = (tags as IReadOnlyList<object?>)!.Select(item =>
            Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(ExpectedTagTexts, tagValues);

        Assert.False(WorkflowStartProposalFieldRule.TryNormalize(Field("tags"), DeniedTagValues, Now,
            out _, out var multiError));
        Assert.Contains("标签", multiError, StringComparison.Ordinal);
    }

    [Fact]
    public void 非法格式返回可读错误()
    {
        Assert.False(WorkflowStartProposalFieldRule.TryNormalize(Field("amount"), "不是数字", Now,
            out _, out var numberError));
        Assert.Contains("金额", numberError, StringComparison.Ordinal);

        Assert.False(WorkflowStartProposalFieldRule.TryNormalize(Field("day"), "下周五", Now,
            out _, out var dateError));
        Assert.Contains("日期", dateError, StringComparison.Ordinal);
    }

    [Fact]
    public void 提案载荷往返序列化保留服务端字段()
    {
        var payload = new WorkflowStartActionPayload(
            "leave", 5, "12", "AI20261214-abcdef-0001", "BILL-1", "请假申请",
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["amount"] = 10m },
            null,
            [new WorkflowVariableSource("amount", "扣 10 元")],
            StartOnline: false);

        var restored = WorkflowStartPayload.Deserialize(WorkflowStartPayload.Serialize(payload));

        Assert.NotNull(restored);
        Assert.Equal("AI20261214-abcdef-0001", restored!.BusinessId);
        Assert.Equal("12", restored.ExpectedRevision);
        Assert.Single(restored.VariableSources);
        Assert.Equal("扣 10 元", restored.VariableSources[0].Quote);
        Assert.Equal("10", Convert.ToString(restored.Variables["amount"],
            System.Globalization.CultureInfo.InvariantCulture));
    }
}
