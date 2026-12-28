using System.Globalization;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Install;

// 演示数据分块：运行期单据（已完成的实例 + 已办轨迹 + 抄送 + 单据投影 + 示例业务表）。
// 只写终态实例：待办/审批动作不会被演示数据污染，也不会出现"点开就报错"的断头流程。
internal static partial class WorkflowDemoSeed
{
    /// <summary>演示审批人：取超管，保证演示数据在任意授权口径下都能被开放。</summary>
    private static readonly string DemoApprover = SeedCreateBy.ToString(CultureInfo.InvariantCulture);

    /// <summary>请假示例单（与请假实例业务 id 对应）</summary>
    private const long DemoLeaveId = DemoSeedIdBase + 501L;

    /// <summary>请假示例草稿单（未关联实例，演示"暂存后可继续提交"）</summary>
    private const long DemoLeaveDraftId = DemoSeedIdBase + 502L;

    /// <summary>报销演示单业务 id（真实发起时形如 {form_code}-{雪花}，此处固定值便于演示对账）</summary>
    private const string ExpenseBusinessId = "demo_expense_claim-1780000000000000001";

    /// <summary>采购演示单业务 id</summary>
    private const string PurchaseBusinessId = "demo_purchase_apply-1780000000000000009";

    private static async Task<WorkflowDemoTouch> SeedRuntimeAsync(ISeedDataAccess seed, DateTime now,
        IReadOnlySet<long> definitionIds, CancellationToken cancellationToken)
    {
        var touch = WorkflowDemoTouch.Empty;

        if (definitionIds.Contains(LeaveDefinitionId))
        {
            var leaveIds = new[] { DemoLeaveId, DemoLeaveDraftId };
            touch += await InsertMissingAsync<TestLeave>(seed, leave => leaveIds.Contains(leave.Id),
                BuildDemoLeaves(now), leave => leave.Id, cancellationToken);

            var leaveInstanceIds = new[] { DemoSeedIdBase + 101L };
            touch += await EnsureLogicalAsync<FlowInstance>(seed,
                instance => leaveInstanceIds.Contains(instance.Id), [BuildLeaveInstance(now)],
                instance => instance.Id, now, cancellationToken);

            var leaveHisTaskIds = new[] { DemoSeedIdBase + 201L, DemoSeedIdBase + 202L };
            touch += await EnsureLogicalAsync<FlowHisTask>(seed,
                task => leaveHisTaskIds.Contains(task.Id), BuildLeaveHisTasks(now),
                task => task.Id, now, cancellationToken);
        }

        if (definitionIds.Contains(ExpenseDefinitionId))
        {
            var expenseInstanceIds = new[] { DemoSeedIdBase + 102L };
            touch += await EnsureLogicalAsync<FlowInstance>(seed,
                instance => expenseInstanceIds.Contains(instance.Id), [BuildExpenseInstance(now)],
                instance => instance.Id, now, cancellationToken);

            var expenseHisTaskIds = new[] { DemoSeedIdBase + 211L, DemoSeedIdBase + 212L, DemoSeedIdBase + 213L };
            touch += await EnsureLogicalAsync<FlowHisTask>(seed,
                task => expenseHisTaskIds.Contains(task.Id), BuildExpenseHisTasks(now),
                task => task.Id, now, cancellationToken);

            var formDataIds = new[] { DemoSeedIdBase + 301L };
            touch += await EnsureLogicalAsync<FlowFormData>(seed,
                data => formDataIds.Contains(data.Id), [BuildExpenseFormData(now)],
                data => data.Id, now, cancellationToken);

            var ccIds = new[] { DemoSeedIdBase + 401L };
            touch += await EnsureLogicalAsync<FlowCc>(seed, cc => ccIds.Contains(cc.Id), [BuildExpenseCc(now)],
                cc => cc.Id, now, cancellationToken);
        }

        if (definitionIds.Contains(PurchaseDefinitionId))
        {
            var purchaseInstanceIds = new[] { DemoSeedIdBase + 103L };
            touch += await EnsureLogicalAsync<FlowInstance>(seed,
                instance => purchaseInstanceIds.Contains(instance.Id), [BuildPurchaseInstance(now)],
                instance => instance.Id, now, cancellationToken);

            var purchaseHisTaskIds = new[] { DemoSeedIdBase + 221L, DemoSeedIdBase + 222L };
            touch += await EnsureLogicalAsync<FlowHisTask>(seed,
                task => purchaseHisTaskIds.Contains(task.Id), BuildPurchaseHisTasks(now),
                task => task.Id, now, cancellationToken);

            var formDataIds = new[] { DemoSeedIdBase + 302L };
            touch += await EnsureLogicalAsync<FlowFormData>(seed,
                data => formDataIds.Contains(data.Id), [BuildPurchaseFormData(now)],
                data => data.Id, now, cancellationToken);
        }

        return touch;
    }

    /// <summary>请假单：一张已完成（对应请假实例）、一张草稿（演示业务端"暂存"形态）。</summary>
    private static List<TestLeave> BuildDemoLeaves(DateTime now) =>
    [
        new()
        {
            Id = DemoLeaveId,
            // 演示单号刻意不走 LEAVE_APPLY 规则，避免与业务端自动取号撞车
            ApplyCode = "QJ-DEMO-0001",
            LeaveType = "1",
            StartDate = now.AddDays(-6).Date,
            EndDate = now.AddDays(-5).Date,
            LeaveDays = 2,
            Remark = "家中有事（演示数据）",
            Status = WorkflowStatus.Finish,
            CreateDept = SeedCreateDept,
            CreateBy = SeedCreateBy,
            CreateTime = now.AddDays(-7),
            UpdateTime = now.AddDays(-5)
        },
        new()
        {
            Id = DemoLeaveDraftId,
            ApplyCode = "QJ-DEMO-0002",
            LeaveType = "3",
            StartDate = now.AddDays(3).Date,
            EndDate = now.AddDays(3).Date,
            LeaveDays = 1,
            Remark = "计划调休（演示草稿，可在业务端继续提交）",
            Status = WorkflowStatus.Draft,
            CreateDept = SeedCreateDept,
            CreateBy = SeedCreateBy,
            CreateTime = now.AddDays(-1),
            UpdateTime = now.AddDays(-1)
        }
    ];

    private static FlowInstance BuildLeaveInstance(DateTime now) => Instance(
        DemoSeedIdBase + 101L, LeaveDefinitionId, DemoLeaveId.ToString(CultureInfo.InvariantCulture), "QJ-DEMO-0001",
        "事假 2 天（演示）",
        SerializeJson(new { initiator = DemoInitiator, leaveDays = 2, leaveType = "1" }),
        WorkflowFormBinding.Business(LeaveFormRoute).ToStorageJson(), now.AddDays(-7), now.AddDays(-5));

    private static List<FlowHisTask> BuildLeaveHisTasks(DateTime now) =>
    [
        HisTask(DemoSeedIdBase + 201L, LeaveDefinitionId, DemoSeedIdBase + 101L, "apply", "请假申请", "manager", "部门主管审批",
            WorkflowSkipType.Pass, WorkflowTaskStatus.Pass, "申请事假 2 天，请审批",
            WorkflowFormBinding.Business(LeaveFormRoute).ToStorageJson(),
            SerializeJson(new { initiator = DemoInitiator, leaveDays = 2, leaveType = "1" }),
            now.AddDays(-7).AddHours(1), now.AddDays(-7).AddHours(2)),
        HisTask(DemoSeedIdBase + 202L, LeaveDefinitionId, DemoSeedIdBase + 101L, "manager", "部门主管审批", "end", "结束",
            WorkflowSkipType.Pass, WorkflowTaskStatus.Pass, "同意",
            WorkflowFormBinding.Business(LeaveFormRoute).ToStorageJson(),
            SerializeJson(new { initiator = DemoInitiator, leaveDays = 2, leaveType = "1" }),
            now.AddDays(-6), now.AddDays(-5))
    ];

    private static FlowInstance BuildExpenseInstance(DateTime now) => Instance(
        DemoSeedIdBase + 102L, ExpenseDefinitionId, ExpenseBusinessId, "BX-2026-0001", "客户现场支持差旅报销（演示）",
            MergeFormDataVariable(DemoInitiator, ExpenseFormDataJson(now)),
            WorkflowFormBinding.Online(ExpenseFormId, ExpenseFormVersionId).ToStorageJson(),
            now.AddDays(-4), now.AddDays(-2));

    private static List<FlowHisTask> BuildExpenseHisTasks(DateTime now)
    {
        var formBinding = WorkflowFormBinding.Online(ExpenseFormId, ExpenseFormVersionId).ToStorageJson();
        var variable = MergeFormDataVariable(DemoInitiator, ExpenseFormDataJson(now));
        return
        [
            HisTask(DemoSeedIdBase + 211L, ExpenseDefinitionId, DemoSeedIdBase + 102L, "apply", "提交报销", "finance", "财务审核",
                WorkflowSkipType.Pass, WorkflowTaskStatus.Pass, "差旅报销 860.5 元，请审核", formBinding, variable,
                now.AddDays(-4).AddHours(1), now.AddDays(-4).AddHours(3)),
            HisTask(DemoSeedIdBase + 212L, ExpenseDefinitionId, DemoSeedIdBase + 102L, "finance", "财务审核", "end", "结束",
                WorkflowSkipType.Pass, WorkflowTaskStatus.Pass, "票据齐全，同意报销", formBinding, variable,
                now.AddDays(-3), now.AddDays(-2)),
            // 抄送轨迹（flow_status=copy）：只落在「我的抄送」，不进入「我的已办」
            HisTask(DemoSeedIdBase + 213L, ExpenseDefinitionId, DemoSeedIdBase + 102L, "finance", "财务审核", null, null,
                WorkflowSkipType.None, WorkflowTaskStatus.Copy, "抄送财务备案", formBinding, variable,
                now.AddDays(-2), now.AddDays(-2))
        ];
    }

    private static FlowFormData BuildExpenseFormData(DateTime now) => FormData(
        DemoSeedIdBase + 301L, ExpenseFormId, ExpenseFormVersionId, ExpenseDefinitionId, DemoSeedIdBase + 102L, ExpenseBusinessId,
        "客户现场支持差旅报销（演示）", ExpenseFormDataJson(now), now.AddDays(-4));

    private static FlowCc BuildExpenseCc(DateTime now) => new()
    {
        Id = DemoSeedIdBase + 401L,
        InstanceId = DemoSeedIdBase + 102L,
        HisTaskId = DemoSeedIdBase + 213L,
        UserId = DemoInitiator,
        ReadStatus = WorkflowCcReadStatus.Unread,
        DelFlag = "0",
        CreateDept = SeedCreateDept,
        CreateBy = SeedCreateBy,
        CreateTime = now.AddDays(-2)
    };

    private static FlowInstance BuildPurchaseInstance(DateTime now) => Instance(
        DemoSeedIdBase + 103L, PurchaseDefinitionId, PurchaseBusinessId, "CG-2026-0001", "办公耗材采购（演示）",
            MergeFormDataVariable(DemoInitiator, PurchaseFormDataJson(now)),
            WorkflowFormBinding.Online(PurchaseFormId, PurchaseFormVersionId).ToStorageJson(),
            now.AddDays(-2), now.AddDays(-1));

    private static List<FlowHisTask> BuildPurchaseHisTasks(DateTime now)
    {
        var formBinding = WorkflowFormBinding.Online(PurchaseFormId, PurchaseFormVersionId).ToStorageJson();
        var variable = MergeFormDataVariable(DemoInitiator, PurchaseFormDataJson(now));
        return
        [
            HisTask(DemoSeedIdBase + 221L, PurchaseDefinitionId, DemoSeedIdBase + 103L, "apply", "申请采购", "manager", "部门主管审批",
                WorkflowSkipType.Pass, WorkflowTaskStatus.Pass, "申请采购 A4 打印纸 20 包", formBinding, variable,
                now.AddDays(-2).AddHours(1), now.AddDays(-2).AddHours(2)),
            HisTask(DemoSeedIdBase + 222L, PurchaseDefinitionId, DemoSeedIdBase + 103L, "manager", "部门主管审批", "end", "结束",
                WorkflowSkipType.Pass, WorkflowTaskStatus.Pass, "同意采购，注意预算", formBinding, variable,
                now.AddDays(-1), now.AddDays(-1).AddHours(1))
        ];
    }

    private static FlowFormData BuildPurchaseFormData(DateTime now) => FormData(
        DemoSeedIdBase + 302L, PurchaseFormId, PurchaseFormVersionId, PurchaseDefinitionId, DemoSeedIdBase + 103L, PurchaseBusinessId,
        "办公耗材采购（演示）", PurchaseFormDataJson(now), now.AddDays(-2));

    private static FlowInstance Instance(long id, long definitionId, string businessId, string businessCode,
        string businessTitle, string variable, string? formBinding, DateTime createTime, DateTime updateTime) => new()
    {
        Id = id,
        DefinitionId = definitionId,
        DefinitionVersion = WorkflowConstants.InitialVersion,
        BusinessId = businessId,
        BusinessCode = businessCode,
        BusinessTitle = businessTitle,
        // 终态实例逻辑上应清空活跃业务号；演示行保留业务 id，兼容 SQL Server「唯一索引仅允许一个 NULL」的限制
        ActiveBusinessKey = businessId,
        NodeType = WorkflowNodeType.End,
        NodeCode = "end",
        NodeName = "结束",
        Variable = variable,
        FlowStatus = WorkflowStatus.Finish,
        ActivityStatus = WorkflowActivityStatus.Active,
        FormBinding = formBinding,
        DelFlag = "0",
        CreateDept = SeedCreateDept,
        CreateBy = DemoInitiator,
        CreateTime = createTime,
        UpdateTime = updateTime,
        Version = 1
    };

    private static FlowHisTask HisTask(long id, long definitionId, long instanceId, string nodeCode, string nodeName,
        string? targetNodeCode, string? targetNodeName, string skipType, string flowStatus, string? message,
        string? formBinding, string? variable, DateTime createTime, DateTime updateTime) => new()
    {
        Id = id,
        DefinitionId = definitionId,
        InstanceId = instanceId,
        // 已完成任务对应的待办行已删除，历史行不再回指存量任务
        TaskId = 0,
        NodeCode = nodeCode,
        NodeName = nodeName,
        NodeType = WorkflowNodeType.Between,
        TargetNodeCode = targetNodeCode,
        TargetNodeName = targetNodeName,
        Approver = DemoApprover,
        CooperateType = "none",
        SkipType = skipType,
        FlowStatus = flowStatus,
        FormBinding = formBinding,
        Message = message,
        ApproverSnapshot = DemoApprover,
        Variable = variable,
        DelFlag = "0",
        CreateDept = SeedCreateDept,
        CreateBy = SeedCreateBy,
        CreateTime = createTime,
        UpdateTime = updateTime
    };

    private static FlowFormData FormData(long id, long formId, long formVersionId, long definitionId, long instanceId,
        string businessId, string businessTitle, string data, DateTime createTime) => new()
    {
        Id = id,
        FormId = formId,
        FormVersionId = formVersionId,
        DefinitionId = definitionId,
        InstanceId = instanceId,
        BusinessId = businessId,
        BusinessTitle = businessTitle,
        Data = data,
        DelFlag = "0",
        CreateDept = SeedCreateDept,
        CreateBy = SeedCreateBy,
        CreateTime = createTime
    };
}
