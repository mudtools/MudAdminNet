using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 节点超时自动审批配置（节点 ext 的 <c>timeout</c>=ISO-8601 时长 → TIMER_TASK 等待行）。
/// 源端该能力由应用侧 create 监听器 + 外部调度实现，本端统一落入事件等待模型。
/// </summary>
public class WorkflowTimeoutTests
{
    private static FlowNode Node(string? ext)
        => new() { NodeCode = "approve", NodeName = "主管审批", Ext = ext };

    [Theory]
    [InlineData("[{\"code\":\"timeout\",\"value\":\"PT30M\"}]", 30)]
    [InlineData("[{\"code\":\"timeout\",\"value\":\"P1D\"}]", 1440)]
    [InlineData("{\"timeout\":\"PT2H\"}", 120)]
    public void 超时配置_应解析ISO时长(string ext, int minutes)
        => Assert.Equal(TimeSpan.FromMinutes(minutes), WorkflowNodeTimeout.TryParse(Node(ext)));

    [Theory]
    [InlineData(null)]
    [InlineData("[]")]
    [InlineData("[{\"code\":\"VariablesEnum\",\"value\":\"a=1\"}]")]
    [InlineData("[{\"code\":\"timeout\",\"value\":\"abc\"}]")]
    [InlineData("[{\"code\":\"timeout\",\"value\":\"-5\"}]")]
    public void 未配置或非法_应视为未启用(string? ext)
        => Assert.Null(WorkflowNodeTimeout.TryParse(Node(ext)));

    [Fact]
    public void 等待行_应挂接待办并按创建时间起算()
    {
        var baseline = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Unspecified);
        var wait = WorkflowNodeTimeout.CreateWait(Node("[{\"code\":\"timeout\",\"value\":\"PT2H\"}]"),
            9, 10, 11, baseline);

        Assert.NotNull(wait);
        Assert.Equal(WorkflowEventType.TimerTask, wait!.EventType);
        Assert.Equal(11L, wait.AttachedTaskId);
        Assert.Equal(10L, wait.InstanceId);
        Assert.Equal(9L, wait.DefinitionId);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, wait.Status);
        Assert.Equal(WorkflowEventTriggerType.After, wait.TriggerType);
        Assert.Equal(baseline.AddHours(2), wait.NextTriggerAt);
    }

    [Theory]
    [InlineData("transferTo:")]
    [InlineData("transferTo:   ")]
    [InlineData("unknown")]
    public void 非法超时策略_保存与运行期均拒绝(string action)
    {
        var node = Node($"[{{\"code\":\"timeout\",\"value\":\"PT2H\"}},{{\"code\":\"timeoutAction\",\"value\":\"{action}\"}}]");

        Assert.Throws<DomainException>(() => WorkflowNodeTimeout.EnsureValid(node));
        Assert.Throws<DomainException>(() => WorkflowNodeTimeout.ParsePlan(node));
        Assert.Throws<DomainException>(() => WorkflowNodeTimeout.CreateWaits(node, 9, 10, 11, DateTime.UtcNow));
    }

    [Fact]
    public void 合法转办策略_应保留目标()
    {
        var plan = WorkflowNodeTimeout.ParsePlan(Node(
            "[{\"code\":\"timeout\",\"value\":\"PT2H\"},{\"code\":\"timeoutAction\",\"value\":\"transferTo:leader\"}]"));

        Assert.Equal(WorkflowTimeoutAction.TransferTo, plan!.Action);
        Assert.Equal("leader", plan.TransferFlag);
    }

    [Fact]
    public void 未配置超时_不生成等待行()
        => Assert.Null(WorkflowNodeTimeout.CreateWait(Node(null), 9, 10, 11, DateTime.UtcNow));
}
