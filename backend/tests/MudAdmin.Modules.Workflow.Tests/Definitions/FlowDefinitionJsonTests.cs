using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// DefJson 往返（源 DefJson.copyDef 双向转换）：设计器保存 / 导入导出必须保留节点事件配置与跳转条件，
/// 否则重新保存会静默丢失定时/消息事件节点。
/// </summary>
public class FlowDefinitionJsonTests
{
    [Fact]
    public void 往返_应保留节点事件字段与跳转条件()
    {
        var definition = new FlowDefinition
        {
            Id = 10, FlowCode = "demo", FlowName = "演示", Version = "2", IsPublish = 1,
            ModelValue = "MIMIC"
        };
        var nodes = new List<FlowNode>
        {
            new() { NodeType = WorkflowNodeType.Start, NodeCode = "start", NodeName = "开始", NodeRatio = "0" },
            new()
            {
                NodeType = WorkflowNodeType.Between, NodeCode = "timer", NodeName = "等待",
                NodeRatio = "0", EventType = WorkflowEventType.TimerCatch, EventName = "timer.event",
                Ext = "[{\"code\":\"eventTriggerType\",\"value\":\"AFTER\"}]"
            },
            new() { NodeType = WorkflowNodeType.End, NodeCode = "end", NodeName = "结束", NodeRatio = "0" }
        };
        var skips = new List<FlowSkip>
        {
            new() { NowNodeCode = "start", NextNodeCode = "timer", SkipType = WorkflowSkipType.Pass },
            new()
            {
                NowNodeCode = "timer", NextNodeCode = "end", SkipType = WorkflowSkipType.Pass,
                SkipCondition = "gt@@leaveDays|2"
            }
        };

        var json = FlowDefinitionJson.Serialize(FlowDefinitionJson.FromEntities(definition, nodes, skips));
        var (restored, restoredNodes, restoredSkips) = FlowDefinitionJson.ToEntities(
            FlowDefinitionJson.Deserialize(json));

        Assert.Equal("demo", restored.FlowCode);
        Assert.Equal("2", restored.Version);

        var timerNode = restoredNodes.Single(node => node.NodeCode == "timer");
        Assert.Equal(WorkflowEventType.TimerCatch, timerNode.EventType);
        Assert.Equal("timer.event", timerNode.EventName);
        Assert.Contains("eventTriggerType", timerNode.Ext);

        Assert.Equal("gt@@leaveDays|2", restoredSkips.Single(skip => skip.NowNodeCode == "timer").SkipCondition);
    }

    [Fact]
    public void 导出_默认不携带主键与节点主键()
    {
        var definition = new FlowDefinition { Id = 99, FlowCode = "c", FlowName = "n" };
        var nodes = new List<FlowNode>
        {
            new() { Id = 1234567890123, NodeType = WorkflowNodeType.Start, NodeCode = "start" }
        };

        var json = FlowDefinitionJson.Serialize(FlowDefinitionJson.FromEntities(definition, nodes, []));

        Assert.Contains("\"id\":99", json);
        Assert.DoesNotContain("1234567890123", json);
    }

    [Fact]
    public void 反序列化空内容应拒绝()
    {
        Assert.Throws<SharedKernel.Exceptions.ServiceException>(() => FlowDefinitionJson.Deserialize("null"));
    }

    [Fact]
    public void 导入_未携带模型字段时按MIMIC落库()
    {
        var defJson = FlowDefinitionJson.Deserialize(
            "{\"flowCode\":\"leave\",\"flowName\":\"请假\",\"nodeList\":[]}");

        var (definition, _, _) = FlowDefinitionJson.ToEntities(defJson);

        Assert.Equal(WorkflowConstants.DesignerModelMimic, definition.ModelValue);
    }
}
