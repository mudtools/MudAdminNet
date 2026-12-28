using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Modules.Workflow.Install;

// 演示数据分块：示例流程定义 / 节点 / 跳转 / 发起范围。
// 三条流程都走"开始 → 申请 → 审批 → 结束"的四段式，并保留退回线；
// 在线表单流程的节点绑定必须与申请节点同一精确版本。
internal static partial class WorkflowDemoSeed
{
    /// <summary>演示流程定义计划。</summary>
    private sealed record DemoFlowPlan(long DefinitionId, string FlowCode, string FlowName, string CategoryId,
        string Icon, string Color, string Description, long? RequiredFormId);

    private static List<DemoFlowPlan> BuildFlowPlans() =>
    [
        new(LeaveDefinitionId, LeaveFlowCode, "请假流程", LeaveCategoryId,
            "mdi:calendar-account-outline", "#1677ff", "员工请假申请：部门主管审批通过后生效", null),
        new(ExpenseDefinitionId, ExpenseFlowCode, "费用报销流程", ExpenseCategoryId,
            "mdi:cash-multiple", "#fa8c16", "费用报销申请：财务复核通过后入账", ExpenseFormId),
        new(PurchaseDefinitionId, PurchaseFlowCode, "采购申请流程", PurchaseCategoryId,
            "mdi:cart-outline", "#722ed1", "采购申请：部门主管审批通过后由采购执行", PurchaseFormId)
    ];

    /// <summary>
    /// 写入示例流程；返回"结构完整、可以安全挂载演示单据/触发器"的定义 id 集合。
    /// 编码已被用户自建流程占用时跳过该条示例（保留用户数据）。
    /// </summary>
    private static async Task<(WorkflowDemoTouch Touch, IReadOnlySet<long> DefinitionIds)> SeedFlowsAsync(
        ISeedDataAccess seed, DateTime now, IReadOnlySet<long> availableFormIds, CancellationToken cancellationToken)
    {
        var touch = WorkflowDemoTouch.Empty;
        var definitionIds = new HashSet<long>();
        foreach (var plan in BuildFlowPlans())
        {
            // 在线表单流程依赖演示内置表单：表单缺失（编码被用户占用）时整条流程跳过，
            // 否则节点会绑定到不存在的表单版本，发起即失败
            if (plan.RequiredFormId is { } formId && !availableFormIds.Contains(formId))
            {
                continue;
            }

            var ensured = await EnsureDefinitionAsync(seed, plan, now, cancellationToken);
            if (ensured is null)
            {
                continue;
            }
            touch += ensured.Value;

            var (nodes, skips) = plan.DefinitionId switch
            {
                LeaveDefinitionId => BuildLeaveStructure(now),
                ExpenseDefinitionId => BuildExpenseStructure(now),
                _ => BuildPurchaseStructure(now)
            };
            touch += await EnsureStructureAsync(seed, nodes, skips, now, cancellationToken);
            touch += await EnsureStartGrantAsync(seed, plan.DefinitionId, now, cancellationToken);
            definitionIds.Add(plan.DefinitionId);
        }
        return (touch, definitionIds);
    }

    private static async Task<WorkflowDemoTouch?> EnsureDefinitionAsync(ISeedDataAccess seed, DemoFlowPlan plan,
        DateTime now, CancellationToken cancellationToken)
    {
        var definitions = await seed.QueryAsync<FlowDefinition>(
            definition => definition.Id == plan.DefinitionId || definition.FlowCode == plan.FlowCode,
            includeDeleted: true, ct: cancellationToken);
        var active = definitions.FirstOrDefault(definition => definition.DelFlag == "0");
        if (active is not null && active.Id != plan.DefinitionId)
        {
            // 编码已被用户自建流程占用：固定主键不同，复用会串数据，直接跳过
            return null;
        }

        var definition = active ?? definitions.FirstOrDefault(item => item.Id == plan.DefinitionId);
        if (definition is null)
        {
            await seed.InsertAsync([BuildDefinition(plan, now)], cancellationToken);
            return new WorkflowDemoTouch(1, 0);
        }
        if (definition.DelFlag == "0")
        {
            return WorkflowDemoTouch.Empty;
        }

        await seed.UpdateAsync<FlowDefinition>(item => item.Id == definition.Id,
            update => update.Set(item => item.DelFlag, "0").Set(item => item.UpdateTime, now),
            includeDeleted: true, ct: cancellationToken);
        return new WorkflowDemoTouch(0, 1);
    }

    /// <summary>节点与跳转按固定主键分别补齐，避免安装中断后重跑出现"定义在、线路缺"的不可用流程。</summary>
    private static async Task<WorkflowDemoTouch> EnsureStructureAsync(ISeedDataAccess seed, List<FlowNode> nodes,
        List<FlowSkip> skips, DateTime now, CancellationToken cancellationToken)
    {
        var nodeIds = nodes.Select(node => node.Id).ToArray();
        var touch = await EnsureLogicalAsync<FlowNode>(seed, node => nodeIds.Contains(node.Id), nodes,
            node => node.Id, now, cancellationToken);

        var skipIds = skips.Select(skip => skip.Id).ToArray();
        touch += await EnsureLogicalAsync<FlowSkip>(seed, skip => skipIds.Contains(skip.Id), skips,
            skip => skip.Id, now, cancellationToken);
        return touch;
    }

    private static FlowDefinition BuildDefinition(DemoFlowPlan plan, DateTime now) => new()
    {
        Id = plan.DefinitionId,
        FlowCode = plan.FlowCode,
        FlowName = plan.FlowName,
        ModelValue = WorkflowConstants.DesignerModelMimic,
        Category = plan.CategoryId,
        Version = WorkflowConstants.InitialVersion,
        IsPublish = WorkflowPublishStatus.Published,
        ActivityStatus = WorkflowActivityStatus.Active,
        Icon = plan.Icon,
        Color = plan.Color,
        Description = plan.Description,
        DelFlag = "0",
        CreateDept = SeedCreateDept,
        CreateBy = SeedCreateBy,
        CreateTime = now
    };

    /// <summary>请假流程：业务表单（/workflow/leave/start），申请人节点携带业务表单字段描述符。</summary>
    private static (List<FlowNode> Nodes, List<FlowSkip> Skips) BuildLeaveStructure(DateTime now)
    {
        List<FlowNode> nodes =
        [
            Node(DemoSeedIdBase + 11L, WorkflowNodeType.Start, LeaveDefinitionId, "start", "开始", "150,200|150,200|0,0|0,0", now,
                nodeRatio: "0"),
            // 业务页面真实路由：前端 register.ts 的 flowComponentsMap 用同一字符串作 key；
            // 定义级默认绑定落在申请人节点（开始节点的 PASS 后继）
            Node(DemoSeedIdBase + 12L, WorkflowNodeType.Between, LeaveDefinitionId, "apply", "请假申请", "300,200|300,200|0,0|0,0", now,
                permissionFlag: "${" + WorkflowConstants.Initiator + "}", nodeRatio: "0",
                formBinding: WorkflowFormBinding.Business(LeaveFormRoute).ToStorageJson(),
                ext: WorkflowDemoFormDescriptor.ApplyFormExt),
            Node(DemoSeedIdBase + 13L, WorkflowNodeType.Between, LeaveDefinitionId, "manager", "部门主管审批",
                "450,200|450,200|0,0|0,0", now,
                permissionFlag: $"role:{SystemConstants.SuperAdminRoleId}", nodeRatio: "100",
                ext: ApprovalExt("leaveDays", "leaveType")),
            Node(DemoSeedIdBase + 14L, WorkflowNodeType.End, LeaveDefinitionId, "end", "结束", "600,200|600,200|0,0|0,0", now,
                nodeRatio: "0")
        ];

        List<FlowSkip> skips =
        [
            Skip(DemoSeedIdBase + 21L, LeaveDefinitionId, "start", WorkflowNodeType.Start, "apply", WorkflowNodeType.Between,
                WorkflowSkipType.Pass, "开始→申请人", "220,200|220,200|0,0|0,0", now),
            Skip(DemoSeedIdBase + 22L, LeaveDefinitionId, "apply", WorkflowNodeType.Between, "manager", WorkflowNodeType.Between,
                WorkflowSkipType.Pass, "提交审批", "370,200|370,200|0,0|0,0", now),
            Skip(DemoSeedIdBase + 23L, LeaveDefinitionId, "manager", WorkflowNodeType.Between, "apply", WorkflowNodeType.Between,
                WorkflowSkipType.Reject, "驳回申请人", "450,260|450,260|0,0|0,0", now),
            Skip(DemoSeedIdBase + 24L, LeaveDefinitionId, "manager", WorkflowNodeType.Between, "end", WorkflowNodeType.End,
                WorkflowSkipType.Pass, "审批通过", "520,200|520,200|0,0|0,0", now)
        ];
        return (nodes, skips);
    }

    /// <summary>费用报销流程：内置在线表单（报销申请单），财务复核节点。</summary>
    private static (List<FlowNode> Nodes, List<FlowSkip> Skips) BuildExpenseStructure(DateTime now)
    {
        List<FlowNode> nodes =
        [
            Node(DemoSeedIdBase + 31L, WorkflowNodeType.Start, ExpenseDefinitionId, "start", "开始", "150,300|150,300|0,0|0,0", now,
                nodeRatio: "0"),
            Node(DemoSeedIdBase + 32L, WorkflowNodeType.Between, ExpenseDefinitionId, "apply", "提交报销",
                "300,300|300,300|0,0|0,0", now,
                permissionFlag: "${" + WorkflowConstants.Initiator + "}", nodeRatio: "0",
                formBinding: WorkflowFormBinding.Online(ExpenseFormId, ExpenseFormVersionId).ToStorageJson()),
            Node(DemoSeedIdBase + 33L, WorkflowNodeType.Between, ExpenseDefinitionId, "finance", "财务审核",
                "450,300|450,300|0,0|0,0", now,
                permissionFlag: $"role:{SystemConstants.SuperAdminRoleId}", nodeRatio: "100",
                ext: ApprovalExt("expenseType", "amount")),
            Node(DemoSeedIdBase + 34L, WorkflowNodeType.End, ExpenseDefinitionId, "end", "结束", "600,300|600,300|0,0|0,0", now,
                nodeRatio: "0")
        ];

        List<FlowSkip> skips =
        [
            Skip(DemoSeedIdBase + 51L, ExpenseDefinitionId, "start", WorkflowNodeType.Start, "apply", WorkflowNodeType.Between,
                WorkflowSkipType.Pass, "开始→申请人", "220,300|220,300|0,0|0,0", now),
            Skip(DemoSeedIdBase + 52L, ExpenseDefinitionId, "apply", WorkflowNodeType.Between, "finance", WorkflowNodeType.Between,
                WorkflowSkipType.Pass, "提交财务", "370,300|370,300|0,0|0,0", now),
            Skip(DemoSeedIdBase + 53L, ExpenseDefinitionId, "finance", WorkflowNodeType.Between, "apply", WorkflowNodeType.Between,
                WorkflowSkipType.Reject, "退回申请人", "450,360|450,360|0,0|0,0", now),
            Skip(DemoSeedIdBase + 54L, ExpenseDefinitionId, "finance", WorkflowNodeType.Between, "end", WorkflowNodeType.End,
                WorkflowSkipType.Pass, "复核通过", "520,300|520,300|0,0|0,0", now)
        ];
        return (nodes, skips);
    }

    /// <summary>采购申请流程：内置在线表单（采购申请单），部门主管审批节点。</summary>
    private static (List<FlowNode> Nodes, List<FlowSkip> Skips) BuildPurchaseStructure(DateTime now)
    {
        List<FlowNode> nodes =
        [
            Node(DemoSeedIdBase + 41L, WorkflowNodeType.Start, PurchaseDefinitionId, "start", "开始", "150,400|150,400|0,0|0,0", now,
                nodeRatio: "0"),
            Node(DemoSeedIdBase + 42L, WorkflowNodeType.Between, PurchaseDefinitionId, "apply", "申请采购",
                "300,400|300,400|0,0|0,0", now,
                permissionFlag: "${" + WorkflowConstants.Initiator + "}", nodeRatio: "0",
                formBinding: WorkflowFormBinding.Online(PurchaseFormId, PurchaseFormVersionId).ToStorageJson()),
            Node(DemoSeedIdBase + 43L, WorkflowNodeType.Between, PurchaseDefinitionId, "manager", "部门主管审批",
                "450,400|450,400|0,0|0,0", now,
                permissionFlag: $"role:{SystemConstants.SuperAdminRoleId}", nodeRatio: "100",
                ext: ApprovalExt("itemName", "quantity", "budget")),
            Node(DemoSeedIdBase + 44L, WorkflowNodeType.End, PurchaseDefinitionId, "end", "结束", "600,400|600,400|0,0|0,0", now,
                nodeRatio: "0")
        ];

        List<FlowSkip> skips =
        [
            Skip(DemoSeedIdBase + 61L, PurchaseDefinitionId, "start", WorkflowNodeType.Start, "apply", WorkflowNodeType.Between,
                WorkflowSkipType.Pass, "开始→申请人", "220,400|220,400|0,0|0,0", now),
            Skip(DemoSeedIdBase + 62L, PurchaseDefinitionId, "apply", WorkflowNodeType.Between, "manager", WorkflowNodeType.Between,
                WorkflowSkipType.Pass, "提交审批", "370,400|370,400|0,0|0,0", now),
            Skip(DemoSeedIdBase + 63L, PurchaseDefinitionId, "manager", WorkflowNodeType.Between, "apply", WorkflowNodeType.Between,
                WorkflowSkipType.Reject, "驳回申请人", "450,460|450,460|0,0|0,0", now),
            Skip(DemoSeedIdBase + 64L, PurchaseDefinitionId, "manager", WorkflowNodeType.Between, "end", WorkflowNodeType.End,
                WorkflowSkipType.Pass, "审批通过", "520,400|520,400|0,0|0,0", now)
        ];
        return (nodes, skips);
    }

    /// <summary>审批节点扩展：按钮权限 + 审批页可写入的流程变量（在线表单取表单字段名）。</summary>
    private static string ApprovalExt(params string[] variables) => SerializeJson(new object[]
    {
        new { code = "ButtonPermissionEnum", value = "back,copy,file,termination,pop,trust,transfer,addSign,subSign" },
        new { code = "VariablesEnum", value = string.Join(',', variables) }
    });

    private static FlowNode Node(long id, int nodeType, long definitionId, string code, string name,
        string coordinate, DateTime now, string? permissionFlag = null, string? nodeRatio = null,
        string? formBinding = null, string? ext = null) => new()
    {
        Id = id,
        NodeType = nodeType,
        DefinitionId = definitionId,
        NodeCode = code,
        NodeName = name,
        PermissionFlag = permissionFlag,
        NodeRatio = nodeRatio,
        Coordinate = coordinate,
        FormBinding = formBinding,
        Ext = ext,
        DelFlag = "0",
        CreateDept = SeedCreateDept,
        CreateBy = SeedCreateBy,
        CreateTime = now
    };

    private static FlowSkip Skip(long id, long definitionId, string nowCode, int nowType, string nextCode, int nextType,
        string skipType, string skipName, string coordinate, DateTime now) => new()
    {
        Id = id,
        DefinitionId = definitionId,
        NowNodeCode = nowCode,
        NowNodeType = nowType,
        NextNodeCode = nextCode,
        NextNodeType = nextType,
        SkipType = skipType,
        SkipName = skipName,
        Coordinate = coordinate,
        DelFlag = "0",
        CreateDept = SeedCreateDept,
        CreateBy = SeedCreateBy,
        CreateTime = now
    };
}
