using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Install;
using MudAdmin.SharedKernel.Serialization;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Tests.Install;

/// <summary>
/// 工作流演示种子包的可运行性校验：写进去的流程必须能发布、表单必须能过白名单、
/// 单据必须是终态（不产生待办）、触发器和连接器必须默认停用。
/// </summary>
public sealed class WorkflowDemoSeedTests
{
    private static readonly long[] DemoDefinitionIds = [1761900000000001001L, 1761900000000001002L, 1761900000000001003L];

    private static readonly string[] DemoFormCodes = ["demo_expense_claim", "demo_purchase_apply"];

    [Fact]
    public async Task 演示流程_三条都应发布且在发起范围开放()
    {
        using var db = new WorkflowSeedDatabase();
        await new WorkflowInstallSeedContributor().SeedDemoAsync(db.Seed, CancellationToken.None);

        var definitions = await db.Fsql.Select<FlowDefinition>()
            .Where(definition => DemoDefinitionIds.Contains(definition.Id))
            .OrderBy(definition => definition.Id)
            .ToListAsync();

        Assert.Equal(DemoDefinitionIds, definitions.Select(definition => definition.Id).ToArray());
        Assert.All(definitions, definition =>
        {
            Assert.Equal(WorkflowPublishStatus.Published, definition.IsPublish);
            Assert.Equal(WorkflowActivityStatus.Active, definition.ActivityStatus);
            Assert.Equal(WorkflowConstants.InitialVersion, definition.Version);
            Assert.StartsWith("demo_", definition.FlowCode);
        });

        var grants = await db.Fsql.Select<ResourceGrant>()
            .Where(grant => grant.ResourceType == WorkflowResourceAccess.DefinitionType)
            .ToListAsync();
        Assert.Equal(3, grants.Count);
        Assert.All(grants, grant =>
        {
            Assert.Contains(grant.ResourceId, DemoDefinitionIds);
            Assert.Equal(ResourceGrantSubjects.Everyone, grant.SubjectType);
            Assert.Equal(0, grant.SubjectId);
            Assert.Equal(WorkflowResourceAccess.StartBit, grant.Actions);
        });
    }

    [Fact]
    public async Task 演示流程结构_应通过发布校验且表单绑定可解析()
    {
        using var db = new WorkflowSeedDatabase();
        await new WorkflowInstallSeedContributor().SeedDemoAsync(db.Seed, CancellationToken.None);

        foreach (var definitionId in DemoDefinitionIds)
        {
            var definition = await db.Fsql.Select<FlowDefinition>().Where(item => item.Id == definitionId)
                .FirstAsync();
            Assert.NotNull(definition);
            var nodes = await db.Fsql.Select<FlowNode>().Where(node => node.DefinitionId == definitionId).ToListAsync();
            var skips = await db.Fsql.Select<FlowSkip>().Where(skip => skip.DefinitionId == definitionId).ToListAsync();

            // 开始 → 申请 → 审批 → 结束 + 一条退回线
            Assert.Equal(4, nodes.Count);
            Assert.Equal(4, skips.Count);

            // 与发布入口同一套校验：结构完整 + 在线表单节点绑定同一精确版本
            FlowDefinitionRules.Structure(definition!, nodes, skips);
            WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);

            var binding = WorkflowFormBinding.ResolveForStart(WorkflowPath.ResolveApplyNode(nodes, skips));
            Assert.NotEqual(WorkflowFormBindingKind.None, binding.Kind);
        }
    }

    [Fact]
    public async Task 演示内置表单_结构与数据都应通过白名单校验()
    {
        using var db = new WorkflowSeedDatabase();
        await new WorkflowInstallSeedContributor().SeedDemoAsync(db.Seed, CancellationToken.None);

        var forms = await db.Fsql.Select<FlowForm>().OrderBy(form => form.Id).ToListAsync();
        Assert.Equal(2, forms.Count);
        var versions = await db.Fsql.Select<FlowFormVersionRecord>().ToListAsync();
        var dataRows = await db.Fsql.Select<FlowFormData>().ToListAsync();
        Assert.Equal(2, versions.Count);
        Assert.Equal(2, dataRows.Count);

        foreach (var form in forms)
        {
            Assert.Equal(FlowForm.TypeInternal, form.FormType);
            Assert.Equal(WorkflowPublishStatus.Published, form.IsPublish);
            Assert.Contains(form.FormCode, DemoFormCodes);

            var version = versions.Single(item => item.Id == form.CurrentVersionId);
            Assert.Equal(form.Id, version.FormId);
            Assert.Equal(WorkflowPublishStatus.Published, version.IsPublish);
            Assert.Equal(1, version.Version);

            // 结构：form-create 白名单（类型/键/字段名/体积/深度）
            WorkflowFormRuleValidator.ValidateSchema(version.FormContent);

            // 数据：与结构字段一一对应，发起/办理时不会被必填与未知字段拦下
            var formData = dataRows.Single(item => item.FormId == form.Id);
            Assert.Equal(form.Id, formData.FormId);
            Assert.Equal(version.Id, formData.FormVersionId);
            var values = JsonSerializer.Deserialize<Dictionary<string, object?>>(formData.Data!, JsonDefaults.Web);
            WorkflowFormRuleValidator.ValidateData(version.FormContent, values);
        }
    }

    [Fact]
    public async Task 演示单据_都应是终态并带完整审批轨迹()
    {
        using var db = new WorkflowSeedDatabase();
        await new WorkflowInstallSeedContributor().SeedDemoAsync(db.Seed, CancellationToken.None);

        var instances = await db.Fsql.Select<FlowInstance>().OrderBy(instance => instance.Id).ToListAsync();
        Assert.Equal(3, instances.Count);
        Assert.All(instances, instance =>
        {
            Assert.Contains(instance.DefinitionId, DemoDefinitionIds);
            // 只播终态：安装完成后不会多出待办或可审批任务
            Assert.Equal(WorkflowStatus.Finish, instance.FlowStatus);
            Assert.Equal(WorkflowNodeType.End, instance.NodeType);
            Assert.NotNull(instance.FormBinding);
            Assert.False(string.IsNullOrWhiteSpace(instance.Variable));
        });
        // 活跃业务号非空且互不重复：兼容唯一索引只允许一个 NULL 的库
        Assert.Equal(instances.Count, instances.Select(instance => instance.ActiveBusinessKey).Distinct().Count());
        Assert.All(instances, instance => Assert.False(string.IsNullOrWhiteSpace(instance.ActiveBusinessKey)));

        var hisTasks = await db.Fsql.Select<FlowHisTask>().OrderBy(task => task.Id).ToListAsync();
        Assert.Equal(7, hisTasks.Count);
        Assert.All(hisTasks, task =>
        {
            Assert.Contains(task.InstanceId, instances.Select(instance => instance.Id));
            Assert.Equal(WorkflowNodeType.Between, task.NodeType);
        });

        // 抄送轨迹单独落 flow_cc，进入「我的抄送」而不是「我的已办」
        var copies = hisTasks.Where(task => task.FlowStatus == WorkflowTaskStatus.Copy).ToList();
        Assert.Single(copies);
        var cc = await db.Fsql.Select<FlowCc>().FirstAsync();
        Assert.NotNull(cc);
        Assert.Equal(copies[0].Id, cc.HisTaskId);
        Assert.Equal(WorkflowCcReadStatus.Unread, cc.ReadStatus);

        // 业务端请假单：一张已完成、一张草稿
        var leaves = await db.Fsql.Select<TestLeave>().OrderBy(leave => leave.Id).ToListAsync();
        Assert.Equal(2, leaves.Count);
        Assert.Contains(leaves, leave => leave.Status == WorkflowStatus.Finish);
        Assert.Contains(leaves, leave => leave.Status == WorkflowStatus.Draft);
    }

    [Fact]
    public async Task 演示触发器与连接器_都应默认停用且不带密钥()
    {
        using var db = new WorkflowSeedDatabase();
        await new WorkflowInstallSeedContributor().SeedDemoAsync(db.Seed, CancellationToken.None);

        var triggers = await db.Fsql.Select<FlowTrigger>().OrderBy(trigger => trigger.Id).ToListAsync();
        Assert.Equal(2, triggers.Count);
        Assert.All(triggers, trigger =>
        {
            Assert.Contains(trigger.DefinitionId, DemoDefinitionIds);
            Assert.Equal(WorkflowTriggerSourceType.Timer, trigger.SourceType);
            Assert.Equal(0, trigger.Enabled);
            // 停用 + 不预置下次触发时间：安装完成后 JobWorker 不会自行发起流程
            Assert.Null(trigger.NextFireAt);
            Assert.False(string.IsNullOrWhiteSpace(trigger.TimerCron));
            Assert.False(string.IsNullOrWhiteSpace(trigger.TimerTimezone));
            Assert.Null(trigger.WebhookSecret);
        });

        var connectors = await db.Fsql.Select<FlowConnector>().ToListAsync();
        var connector = Assert.Single(connectors);
        Assert.Equal(0, connector.Enabled);
        Assert.StartsWith("https://", connector.BaseUrl, StringComparison.Ordinal);
        Assert.Equal(WorkflowConnectorCredentialType.None, connector.CredentialType);
        Assert.Null(connector.CredentialSecret);
    }
}
