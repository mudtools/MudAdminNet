using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>办理时长格式化（对应源 DateUtils.formatBetweenBySecond）</summary>
public class WorkflowDurationTests
{
    private static readonly DateTime Start = new(2026, 11, 18, 9, 0, 0, DateTimeKind.Unspecified);

    [Fact]
    public void 缺少任一端应返回空()
    {
        Assert.Null(WorkflowDuration.Format(null, Start));
        Assert.Null(WorkflowDuration.Format(Start, null));
    }

    [Fact]
    public void 应拼接非零部分()
    {
        var end = Start.AddDays(1).AddHours(2).AddMinutes(3).AddSeconds(4);

        Assert.Equal("1天2小时3分钟4秒", WorkflowDuration.Format(Start, end));
    }

    [Fact]
    public void 零时长应返回零秒()
        => Assert.Equal("0秒", WorkflowDuration.Format(Start, Start));

    [Fact]
    public void 结束早于开始应兜底为零秒()
        => Assert.Equal("0秒", WorkflowDuration.Format(Start, Start.AddMinutes(-5)));

    [Fact]
    public void 仅分钟应省略零值段()
        => Assert.Equal("5分钟", WorkflowDuration.Format(Start, Start.AddMinutes(5)));
}
