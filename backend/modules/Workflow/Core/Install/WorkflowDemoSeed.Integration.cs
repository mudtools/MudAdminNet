using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Install;

// 演示数据分块：集成配置（定时触发器 + 出站连接器）。
// 触发器与连接器一律 Enabled=0、无密钥、NextFireAt 为空：只展示配置形态，
// 安装完成后既不会自行发起流程，也不会向任何外部地址发起请求。
internal static partial class WorkflowDemoSeed
{
    /// <summary>演示连接器</summary>
    private const long DemoConnectorId = DemoSeedIdBase + 701L;

    private static async Task<WorkflowDemoTouch> SeedIntegrationAsync(ISeedDataAccess seed, DateTime now,
        IReadOnlySet<long> definitionIds, CancellationToken cancellationToken)
    {
        var touch = WorkflowDemoTouch.Empty;

        // 触发器绑定流程定义：定义不存在（用户占用编码）时跳过，避免悬挂引用
        var triggers = BuildTriggers(now).Where(trigger => definitionIds.Contains(trigger.DefinitionId)).ToList();
        if (triggers.Count > 0)
        {
            var triggerIds = triggers.Select(trigger => trigger.Id).ToArray();
            touch += await EnsureLogicalAsync<FlowTrigger>(seed, trigger => triggerIds.Contains(trigger.Id), triggers,
                trigger => trigger.Id, now, cancellationToken);
        }

        var connectorIds = new[] { DemoConnectorId };
        touch += await EnsureLogicalAsync<FlowConnector>(seed, connector => connectorIds.Contains(connector.Id),
            [BuildConnector(now)], connector => connector.Id, now, cancellationToken);
        return touch;
    }

    /// <summary>
    /// 两条定时触发器示例：工作日提醒（请假）与每月归集（报销）。
    /// 默认停用，避免安装完就自动生成虚假单据；时区固定 Asia/Shanghai，启用前无需再改。
    /// </summary>
    private static List<FlowTrigger> BuildTriggers(DateTime now) =>
    [
        new()
        {
            Id = DemoSeedIdBase + 601L,
            Code = "demo_leave_workday_reminder",
            Name = "请假流程·工作日提醒（演示）",
            SourceType = WorkflowTriggerSourceType.Timer,
            DefinitionId = LeaveDefinitionId,
            VersionPolicy = WorkflowTriggerVersionPolicy.Latest,
            TimerCron = "0 0 9 ? * MON-FRI",
            TimerTimezone = "Asia/Shanghai",
            NextFireAt = null,
            Enabled = 0,
            Remark = "演示用定时触发器：每个工作日 9 点触发一次；默认停用，启用前请先确认流程与入参映射",
            DelFlag = "0",
            CreateDept = SeedCreateDept,
            CreateBy = SeedCreateBy,
            CreateTime = now
        },
        new()
        {
            Id = DemoSeedIdBase + 602L,
            Code = "demo_expense_monthly_collect",
            Name = "报销流程·每月归集（演示）",
            SourceType = WorkflowTriggerSourceType.Timer,
            DefinitionId = ExpenseDefinitionId,
            VersionPolicy = WorkflowTriggerVersionPolicy.Latest,
            TimerCron = "0 0 2 1 * ?",
            TimerTimezone = "Asia/Shanghai",
            NextFireAt = null,
            Enabled = 0,
            Remark = "演示用定时触发器：每月 1 日凌晨触发一次；默认停用",
            DelFlag = "0",
            CreateDept = SeedCreateDept,
            CreateBy = SeedCreateBy,
            CreateTime = now
        }
    ];

    /// <summary>演示连接器：仅 https 地址、无凭据、停用，只用于展示自动化节点可用的配置项。</summary>
    private static FlowConnector BuildConnector(DateTime now) => new()
    {
        Id = DemoConnectorId,
        Code = "demo_oa_notify",
        Name = "OA 消息通知（演示）",
        BaseUrl = "https://oa.example.com/hooks/workflow",
        Method = "POST",
        Headers = "[{\"name\":\"X-Tenant\",\"value\":\"{{tenantId}}\"}]",
        TimeoutMs = 10_000,
        RetryCount = 1,
        CredentialType = WorkflowConnectorCredentialType.None,
        Enabled = 0,
        Remark = "演示用连接器：示例域名、无凭据且默认停用，不会发起任何外部请求",
        DelFlag = "0",
        CreateDept = SeedCreateDept,
        CreateBy = SeedCreateBy,
        CreateTime = now
    };
}
