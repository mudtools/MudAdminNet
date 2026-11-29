using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 流程定义结构规则（移植源 warm-flow FlowConfigUtil / DefServiceImpl.checkFlowLegal 的用例）：
/// 单测纯函数，不触达数据库。
/// </summary>
public class FlowDefinitionRulesTests
{
    private static FlowDefinition Definition() => new() { Id = 1, FlowCode = "leave", FlowName = "请假" };

    private static FlowNode Node(int nodeType, string code, string? name = null, string? permissionFlag = null)
        => new() { NodeType = nodeType, NodeCode = code, NodeName = name ?? code, PermissionFlag = permissionFlag };

    private static FlowSkip Skip(string now, string next, string skipType = WorkflowSkipType.Pass,
        string? condition = null)
        => new() { NowNodeCode = now, NextNodeCode = next, SkipType = skipType, SkipCondition = condition };

    [Fact]
    public void 办理人校验_自动化节点可缺省办理人()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人", "${initiator}"),
            new()
            {
                NodeType = WorkflowNodeType.Between,
                NodeCode = "auto",
                NodeName = "自动化",
                Ext = "[{\"code\":\"NodeKindEnum\",\"value\":\"automation\"}]"
            },
            Node(WorkflowNodeType.End, "end")
        };

        Assert.Empty(FlowDefinitionRules.FindNodesMissingAssignee(nodes, "apply"));
    }

    [Fact]
    public void 办理人校验_抄送节点缺少抄送人应报告()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人", "${initiator}"),
            new()
            {
                NodeType = WorkflowNodeType.Between,
                NodeCode = "cc1",
                NodeName = "抄送财务",
                Ext = "[{\"code\":\"NodeKindEnum\",\"value\":\"cc\"}]"
            },
            Node(WorkflowNodeType.End, "end")
        };

        var missing = FlowDefinitionRules.FindNodesMissingAssignee(nodes, "apply");

        Assert.Contains("抄送财务", missing);
    }

    [Fact]
    public void 结构校验_合法流程应回填节点类型()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人", "${initiator}"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"),
            Skip("apply", "end")
        };

        FlowDefinitionRules.Structure(Definition(), nodes, skips);

        Assert.All(skips, skip => Assert.NotNull(skip.NowNodeType));
        Assert.Equal(WorkflowNodeType.Between, skips[0].NextNodeType);
        Assert.Equal(WorkflowNodeType.End, skips[1].NextNodeType);
    }

    [Fact]
    public void 结构校验_同一流程绑定不同在线表单应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            new()
            {
                NodeType = WorkflowNodeType.Between,
                NodeCode = "apply",
                NodeName = "申请人",
                PermissionFlag = "${initiator}",
                FormBinding = WorkflowFormBinding.Online(1, 1001).ToStorageJson()
            },
            new()
            {
                NodeType = WorkflowNodeType.Between,
                NodeCode = "approve",
                NodeName = "审批",
                PermissionFlag = "1",
                FormBinding = WorkflowFormBinding.Online(2, 1002).ToStorageJson()
            },
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"),
            Skip("apply", "approve"),
            Skip("approve", "end")
        };

        var error = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));

        Assert.Contains("同一流程只能使用同一精确表单版本", error.Message);
    }

    [Fact]
    public void 结构校验_申请节点未绑定在线表单时后续节点不得单独引入()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人", "${initiator}"),
            new()
            {
                NodeType = WorkflowNodeType.Between,
                NodeCode = "approve",
                NodeName = "审批",
                PermissionFlag = "1",
                FormBinding = WorkflowFormBinding.Online(1, 1001).ToStorageJson()
            },
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"),
            Skip("apply", "approve"),
            Skip("approve", "end")
        };

        var error = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));

        Assert.Contains("申请节点未绑定在线表单", error.Message);
    }

    [Fact]
    public void 结构校验_缺少开始节点应拒绝()
    {
        var nodes = new List<FlowNode> { Node(WorkflowNodeType.Between, "apply") };
        var skips = new List<FlowSkip> { Skip("apply", "end") };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("流程缺少开始节点", ex.Message);
    }

    [Fact]
    public void 结构校验_开始节点多于一个应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start1"),
            Node(WorkflowNodeType.Start, "start2"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip> { Skip("start1", "end"), Skip("start2", "end") };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("开始节点不能超过1个", ex.Message);
    }

    [Fact]
    public void 结构校验_节点编码重复应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply"),
            Node(WorkflowNodeType.Between, "apply")
        };
        var skips = new List<FlowSkip> { Skip("start", "apply"), Skip("apply", "apply") };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("节点编码重复", ex.Message);
    }

    [Fact]
    public void 结构校验_非结束节点必须画跳转线()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.End, "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, []));
        Assert.Contains("必须画跳转线", ex.Message);
    }

    [Fact]
    public void 结构校验_目标节点不存在应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip> { Skip("start", "missing") };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("目标节点编码不存在", ex.Message);
    }

    [Fact]
    public void 结构校验_中间节点同跳转类型同目标应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"),
            Skip("apply", "end"),
            Skip("apply", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("同一个节点不能有相同跳转类型", ex.Message);
    }

    [Fact]
    public void 结构校验_互斥网关同条件同目标应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Serial, "gw"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "gw"),
            Skip("gw", "end", condition: "#amount > 100"),
            Skip("gw", "end", condition: "#amount > 100")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("互斥网关", ex.Message);
    }

    [Fact]
    public void 结构校验_互斥网关同条件不同目标应允许()
    {
        // 源端 key = 条件 + 目标节点：条件相同但目标不同是合法分支
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Serial, "gw"),
            Node(WorkflowNodeType.End, "end1"),
            Node(WorkflowNodeType.End, "end2")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "gw"),
            Skip("gw", "end1", condition: "#amount > 100"),
            Skip("gw", "end2", condition: "#amount > 100")
        };

        FlowDefinitionRules.Structure(Definition(), nodes, skips);
    }

    [Fact]
    public void 结构校验_并行网关同目标应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Parallel, "gw"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "gw"),
            Skip("gw", "end"),
            Skip("gw", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("并行网关", ex.Message);
    }

    [Fact]
    public void 结构校验_中间节点不可同时跳转多个中间节点()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply"),
            Node(WorkflowNodeType.Between, "audit1"),
            Node(WorkflowNodeType.Between, "audit2"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"),
            Skip("apply", "audit1"),
            Skip("apply", "audit2"),
            Skip("audit1", "end"),
            Skip("audit2", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("必须先流转到网关节点", ex.Message);
    }

    [Fact]
    public void 申请人节点_应取开始节点PASS跳转的下一节点()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip> { Skip("start", "apply"), Skip("apply", "end") };

        Assert.Equal("apply", FlowDefinitionRules.ResolveApplyNodeCode(nodes, skips));
    }

    [Fact]
    public void 发布前办理人检查_申请人节点与已配置节点应被排除()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人"),
            Node(WorkflowNodeType.Between, "audit1", "部门经理", "deptLeader"),
            Node(WorkflowNodeType.Between, "audit2", "总经理")
        };

        var missing = FlowDefinitionRules.FindNodesMissingAssignee(nodes, "apply");

        Assert.Equal(["总经理"], missing);
    }

    [Fact]
    public void 结构校验_消息事件缺少事件名应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            new() { NodeType = WorkflowNodeType.Between, NodeCode = "msg", NodeName = "消息等待", EventType = WorkflowEventType.MessageCatch },
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip> { Skip("start", "msg"), Skip("msg", "end") };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("消息事件必须配置事件名称", ex.Message);
    }

    [Fact]
    public void 结构校验_边界事件未挂载节点应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "audit", "审批"),
            new()
            {
                NodeType = WorkflowNodeType.Between, NodeCode = "timer_bd", NodeName = "边界",
                EventType = WorkflowEventType.TimerBoundary, AttachedToNodeCode = "missing"
            },
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "audit"), Skip("audit", "end"), Skip("timer_bd", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("边界事件必须挂载到流程内的其它节点上", ex.Message);
    }

    [Fact]
    public void 结构校验_事件节点与边界节点应通过且不要求办理人()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人"),
            Node(WorkflowNodeType.Between, "audit", "审批", "101"),
            new()
            {
                NodeType = WorkflowNodeType.Between, NodeCode = "timer_bd", NodeName = "超时边界",
                EventType = WorkflowEventType.TimerBoundary, AttachedToNodeCode = "audit"
            },
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"), Skip("apply", "audit"), Skip("audit", "end"), Skip("timer_bd", "end")
        };

        FlowDefinitionRules.Structure(Definition(), nodes, skips);
        Assert.Empty(FlowDefinitionRules.FindNodesMissingAssignee(nodes, "apply"));
    }

    [Fact]
    public void 结构校验_并行分支共用普通汇聚节点应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Parallel, "par", "并行网关"),
            Node(WorkflowNodeType.Between, "a", "审批A", "101"),
            Node(WorkflowNodeType.Between, "b", "审批B", "102"),
            Node(WorkflowNodeType.Between, "join", "汇合审批", "103"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "par"), Skip("par", "a"), Skip("par", "b"),
            Skip("a", "join"), Skip("b", "join"), Skip("join", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("必须汇聚到同一个结束节点或同一个并行/包容网关", ex.Message);
    }

    [Fact]
    public void 结构校验_并行分支经汇聚网关继续流转应通过()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人", "${initiator}"),
            Node(WorkflowNodeType.Parallel, "par", "并行网关"),
            Node(WorkflowNodeType.Between, "a", "审批A", "101"),
            Node(WorkflowNodeType.Between, "b", "审批B", "102"),
            Node(WorkflowNodeType.Parallel, "join", "汇聚网关"),
            Node(WorkflowNodeType.Between, "tail", "后续审批", "103"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"), Skip("apply", "par"), Skip("par", "a"), Skip("par", "b"),
            Skip("a", "join"), Skip("b", "join"), Skip("join", "tail"), Skip("tail", "end")
        };

        FlowDefinitionRules.Structure(Definition(), nodes, skips);
    }

    [Fact]
    public void 结构校验_包容分支汇聚到包容网关应通过()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Inclusive, "inc", "包容网关"),
            Node(WorkflowNodeType.Between, "a", "审批A", "101"),
            Node(WorkflowNodeType.Between, "b", "审批B", "102"),
            Node(WorkflowNodeType.Inclusive, "join", "包容汇聚"),
            Node(WorkflowNodeType.Between, "tail", "后续审批", "103"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "inc"), Skip("inc", "a"), Skip("inc", "b", condition: "eq@@level|high"),
            Skip("a", "join"), Skip("b", "join"), Skip("join", "tail"), Skip("tail", "end")
        };

        FlowDefinitionRules.Structure(Definition(), nodes, skips);
    }

    [Fact]
    public void 结构校验_并行分支汇入互斥网关应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Parallel, "par", "并行网关"),
            Node(WorkflowNodeType.Between, "a", "审批A", "101"),
            Node(WorkflowNodeType.Between, "b", "审批B", "102"),
            Node(WorkflowNodeType.Serial, "gw_merge", "互斥汇聚"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "par"), Skip("par", "a"), Skip("par", "b"),
            Skip("a", "gw_merge"), Skip("b", "gw_merge"),
            Skip("gw_merge", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("不能分散汇聚或汇入互斥网关", ex.Message);
    }

    [Fact]
    public void 结构校验_并行分支内带互斥小菱形应通过()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Parallel, "par", "并行网关"),
            Node(WorkflowNodeType.Between, "a", "审批A", "101"),
            Node(WorkflowNodeType.Serial, "gw_a", "分支内条件"),
            Node(WorkflowNodeType.Between, "a1", "审批A1", "102"),
            Node(WorkflowNodeType.Between, "a2", "审批A2", "103"),
            Node(WorkflowNodeType.Serial, "gw_a_end", "分支内汇聚"),
            Node(WorkflowNodeType.Between, "b", "审批B", "104"),
            Node(WorkflowNodeType.Parallel, "join", "汇聚网关"),
            Node(WorkflowNodeType.Between, "tail", "后续审批", "105"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "par"), Skip("par", "a"), Skip("par", "b"),
            Skip("a", "gw_a"),
            Skip("gw_a", "a1", condition: "le@@days|3"), Skip("gw_a", "a2", condition: "gt@@days|3"),
            Skip("a1", "gw_a_end"), Skip("a2", "gw_a_end"),
            Skip("gw_a_end", "join"),
            Skip("b", "join"),
            Skip("join", "tail"), Skip("tail", "end")
        };

        FlowDefinitionRules.Structure(Definition(), nodes, skips);
    }

    [Fact]
    public void 结构校验_并行分支内嵌套并行分裂应通过()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Parallel, "par", "外层并行"),
            Node(WorkflowNodeType.Between, "a", "审批A", "101"),
            Node(WorkflowNodeType.Parallel, "par_a", "内层并行"),
            Node(WorkflowNodeType.Between, "a1", "审批A1", "102"),
            Node(WorkflowNodeType.Between, "a2", "审批A2", "103"),
            Node(WorkflowNodeType.Parallel, "join_a", "内层汇聚"),
            Node(WorkflowNodeType.Between, "b", "审批B", "104"),
            Node(WorkflowNodeType.Parallel, "join", "外层汇聚"),
            Node(WorkflowNodeType.Between, "tail", "后续审批", "105"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "par"), Skip("par", "a"), Skip("par", "b"),
            Skip("a", "par_a"), Skip("par_a", "a1"), Skip("par_a", "a2"),
            Skip("a1", "join_a"), Skip("a2", "join_a"), Skip("join_a", "join"),
            Skip("b", "join"),
            Skip("join", "tail"), Skip("tail", "end")
        };

        FlowDefinitionRules.Structure(Definition(), nodes, skips);
    }

    [Fact]
    public void 结构校验_分支直接连到汇聚网关应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Parallel, "par", "并行网关"),
            Node(WorkflowNodeType.Between, "a", "审批A", "101"),
            Node(WorkflowNodeType.Parallel, "join", "汇聚网关"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "par"), Skip("par", "a"), Skip("par", "join"),
            Skip("a", "join"), Skip("join", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("分支不能为空", ex.Message);
    }

    [Fact]
    public void 结构校验_分支成环应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Parallel, "par", "并行网关"),
            Node(WorkflowNodeType.Between, "a", "审批A", "101"),
            Node(WorkflowNodeType.Between, "c", "审批C", "102"),
            Node(WorkflowNodeType.Between, "d", "审批D", "103"),
            Node(WorkflowNodeType.Between, "b", "审批B", "104"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "par"), Skip("par", "a"), Skip("par", "b"),
            Skip("a", "c"), Skip("c", "d"), Skip("d", "c"),
            Skip("b", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("存在环路", ex.Message);
    }

    [Fact]
    public void 结构校验_并行分支各自收敛到结束节点应通过()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Parallel, "par", "并行网关"),
            Node(WorkflowNodeType.Between, "a", "审批A", "101"),
            Node(WorkflowNodeType.Between, "b", "审批B", "102"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "par"), Skip("par", "a"), Skip("par", "b"),
            Skip("a", "end"), Skip("b", "end")
        };

        FlowDefinitionRules.Structure(Definition(), nodes, skips);
    }

    [Fact]
    public void 结构校验_经典画布模型应在保存期拒绝()
    {
        var definition = Definition();
        definition.ModelValue = "CLASSICS";
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人", "${initiator}"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip> { Skip("start", "apply"), Skip("apply", "end") };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(definition, nodes, skips));
        Assert.Contains("经典画布", ex.Message);
    }

    [Fact]
    public void 结构校验_模型空值与小写取值统一归一为MIMIC()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人", "${initiator}"),
            Node(WorkflowNodeType.End, "end")
        };

        var empty = Definition();
        empty.ModelValue = "";
        FlowDefinitionRules.Structure(empty, nodes, [Skip("start", "apply"), Skip("apply", "end")]);
        Assert.Equal(WorkflowConstants.DesignerModelMimic, empty.ModelValue);

        var lower = Definition();
        lower.ModelValue = "mimic";
        FlowDefinitionRules.Structure(lower, nodes, [Skip("start", "apply"), Skip("apply", "end")]);
        Assert.Equal(WorkflowConstants.DesignerModelMimic, lower.ModelValue);
    }

    [Fact]
    public void 结构校验_顺签配置应在保存期接受()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人"),
            new() { NodeType = WorkflowNodeType.Between, NodeCode = "audit", NodeName = "顺签审批", PermissionFlag = "101,102", NodeRatio = "100@sequence" },
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"), Skip("apply", "audit"), Skip("audit", "end")
        };

        FlowDefinitionRules.Structure(Definition(), nodes, skips);
        Assert.Equal("100@sequence", nodes.Single(node => node.NodeCode == "audit").NodeRatio);
    }

    [Fact]
    public void 结构校验_顺签配置在网关节点上应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人"),
            new() { NodeType = WorkflowNodeType.Serial, NodeCode = "gw", NodeName = "网关", NodeRatio = "0@sequence" },
            Node(WorkflowNodeType.Between, "audit", "审批", "101"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"), Skip("apply", "gw"), Skip("gw", "audit"), Skip("audit", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("顺签", ex.Message);
    }

    [Fact]
    public void 结构校验_不支持的条件表达式应在保存期拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Serial, "gw", "网关"),
            Node(WorkflowNodeType.Between, "audit", "审批", "101"),
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "gw"),
            Skip("gw", "audit", condition: "#a?.b > 1"),
            Skip("audit", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("条件校验失败", ex.Message);
    }

    [Fact]
    public void 结构校验_票签表达式语法错误应在保存期拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人"),
            new() { NodeType = WorkflowNodeType.Between, NodeCode = "audit", NodeName = "票签审批", PermissionFlag = "101,102", NodeRatio = "spel@@#passNum >" },
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip>
        {
            Skip("start", "apply"), Skip("apply", "audit"), Skip("audit", "end")
        };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("票签表达式校验失败", ex.Message);
    }

    private static string DecisionExt(string rulesJson)
        => "[{\"code\":\"NodeKindEnum\",\"value\":\"decision\"},"
           + "{\"code\":\"DecisionEnum\",\"value\":"
           + System.Text.Json.JsonSerializer.Serialize(rulesJson) + "}]";

    private const string TwoRuleJson = "[{\"when\":\"#{amount > 1000}\",\"target\":\"a1\","
                                       + "\"then\":[{\"variable\":\"level\",\"expression\":\"'high'\"}]},"
                                       + "{\"when\":\"\",\"target\":\"a2\"}]";

    private static List<FlowNode> DecisionNodes(string rulesJson, string? decisionExt = null)
        => new()
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人", "${initiator}"),
            new()
            {
                NodeType = WorkflowNodeType.Between,
                NodeCode = "decide",
                NodeName = "金额分级",
                Ext = decisionExt ?? DecisionExt(rulesJson)
            },
            Node(WorkflowNodeType.Between, "a1", "高额审批", "${initiator}"),
            Node(WorkflowNodeType.Between, "a2", "普通审批", "${initiator}"),
            Node(WorkflowNodeType.End, "end")
        };

    private static List<FlowSkip> DecisionSkips()
        => new()
        {
            Skip("start", "apply"), Skip("apply", "decide"),
            Skip("decide", "a1"), Skip("decide", "a2"),
            Skip("a1", "end"), Skip("a2", "end")
        };

    [Fact]
    public void 结构校验_规则集多出线可用且不要求办理人()
    {
        var nodes = DecisionNodes(TwoRuleJson);
        var skips = DecisionSkips();

        FlowDefinitionRules.Structure(Definition(), nodes, skips);

        Assert.Empty(FlowDefinitionRules.FindNodesMissingAssignee(nodes, "apply"));
    }

    [Fact]
    public void 结构校验_规则集未声明的出线应拒绝()
    {
        var nodes = DecisionNodes(TwoRuleJson);
        var skips = DecisionSkips();
        skips.Add(Skip("decide", "end"));

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("未在规则中声明", ex.Message);
    }

    [Fact]
    public void 结构校验_规则集目标缺少出线应拒绝()
    {
        var nodes = DecisionNodes(TwoRuleJson);
        var skips = DecisionSkips();
        skips.RemoveAll(skip => skip.NowNodeCode == "decide" && skip.NextNodeCode == "a2");

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("缺少通过跳转线", ex.Message);
    }

    [Fact]
    public void 结构校验_规则集目标指向自身应拒绝()
    {
        var nodes = DecisionNodes(
            "[{\"when\":\"#{amount > 1000}\",\"target\":\"decide\"},{\"when\":\"\",\"target\":\"a2\"}]");

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, DecisionSkips()));
        Assert.Contains("不能指向自身", ex.Message);
    }

    [Fact]
    public void 结构校验_规则集放在网关节点上应拒绝()
    {
        var nodes = new List<FlowNode>
        {
            Node(WorkflowNodeType.Start, "start"),
            Node(WorkflowNodeType.Between, "apply", "申请人", "${initiator}"),
            new()
            {
                NodeType = WorkflowNodeType.Serial,
                NodeCode = "gw",
                NodeName = "互斥网关",
                Ext = DecisionExt(TwoRuleJson)
            },
            Node(WorkflowNodeType.End, "end")
        };
        var skips = new List<FlowSkip> { Skip("start", "apply"), Skip("apply", "gw"), Skip("gw", "end") };

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, skips));
        Assert.Contains("必须是普通流转节点", ex.Message);
    }

    [Fact]
    public void 结构校验_规则集缺少else应拒绝()
    {
        var nodes = DecisionNodes("[{\"when\":\"#{amount > 1000}\",\"target\":\"a1\"}]");

        var ex = Assert.Throws<DomainException>(() => FlowDefinitionRules.Structure(Definition(), nodes, DecisionSkips()));
        Assert.Contains("至少需要一条条件规则与一条 else 规则", ex.Message);
    }

    [Fact]
    public void 发布门禁_互斥网关恰有一条默认分支时通过()
    {
        var nodes = new List<FlowNode> { Node(WorkflowNodeType.Serial, "gw", "条件网关") };
        var skips = new List<FlowSkip>
        {
            Skip("gw", "a", condition: "gt@@amount|1000"),
            Skip("gw", "b")
        };

        FlowDefinitionRules.EnsureSerialGatewaysHaveDefaultBranch(nodes, skips);
    }

    [Fact]
    public void 发布门禁_互斥网关缺少默认分支应拒绝()
    {
        var nodes = new List<FlowNode> { Node(WorkflowNodeType.Serial, "gw", "条件网关") };
        var skips = new List<FlowSkip>
        {
            Skip("gw", "a", condition: "gt@@amount|1000"),
            Skip("gw", "b", condition: "le@@amount|1000")
        };

        var error = Assert.Throws<DomainException>(() =>
            FlowDefinitionRules.EnsureSerialGatewaysHaveDefaultBranch(nodes, skips));

        Assert.Contains("条件网关", error.Message);
        Assert.Contains("默认分支", error.Message);
    }

    [Fact]
    public void 发布门禁_互斥网关存在多条默认分支应拒绝()
    {
        var nodes = new List<FlowNode> { Node(WorkflowNodeType.Serial, "gw", "条件网关") };
        var skips = new List<FlowSkip>
        {
            Skip("gw", "a", condition: "gt@@amount|1000"),
            Skip("gw", "b"),
            Skip("gw", "c")
        };

        var error = Assert.Throws<DomainException>(() =>
            FlowDefinitionRules.EnsureSerialGatewaysHaveDefaultBranch(nodes, skips));

        Assert.Contains("只允许保留一条", error.Message);
    }

    [Fact]
    public void 版本计算_空历史应为初始版本()
        => Assert.Equal("1", FlowDefinitionRules.NextVersion([]));

    [Fact]
    public void 版本计算_整数版本取最大值加一()
    {
        var existing = new (string?, DateTime?)[] { ("1", null), ("7", null), ("3", null) };

        Assert.Equal("8", FlowDefinitionRules.NextVersion(existing));
    }

    [Fact]
    public void 版本计算_非整数版本追加后缀()
    {
        var existing = new (string?, DateTime?)[] { ("1_1", new DateTime(2026, 1, 1)), ("1_2", new DateTime(2026, 2, 1)) };

        Assert.Equal("1_2_1", FlowDefinitionRules.NextVersion(existing));
    }
}
