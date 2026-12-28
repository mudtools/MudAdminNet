using MudAdmin.Seeding;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Install;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Modules.Workflow.Tests.Install;

/// <summary>工作流模块声明的安装种子完整性。</summary>
public sealed class WorkflowInstallSeedContributorTests
{
    /// <summary>
    /// 演示流程实例必须由公网演示共享账号发起：参与人守卫非超管只放行本人发起/办理/抄送的实例，
    /// 若实例 create_by 仍为超管，演示号在 DataScope=4 下打开「流程实例」列表会为空。
    /// </summary>
    [Fact]
    public async Task 演示流程实例发起人应指向公网演示账号()
    {
        using var db = new WorkflowSeedDatabase();
        var contributor = new WorkflowInstallSeedContributor();
        await contributor.SeedDemoAsync(db.Seed, CancellationToken.None);

        long[] instanceIds = [1761900000000001101L, 1761900000000001102L, 1761900000000001103L];
        var instances = await db.Fsql.Select<FlowInstance>()
            .Where(instance => instanceIds.Contains(instance.Id))
            .ToListAsync();

        Assert.Equal(instanceIds.Length, instances.Count);
        Assert.All(instances, instance =>
        {
            Assert.Equal(SystemConstants.DemoAccountUserId, instance.CreateBy);
            Assert.Equal(1761000000000000103L, instance.CreateDept);
        });
    }

    [Fact]
    public void 请假示例菜单应已移除_接口权限与演示字典仍保留()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();
        long[] removedMenuIds =
        [
            1761400000000022138L, // 请假申请（示例）
            1761400000000022139L, 1761400000000022140L, 1761400000000022141L,
            1761400000000022142L, 1761400000000022143L // 旧请假按钮
        ];

        // 请假示例菜单不再声明，避免业务端出现示例入口
        Assert.All(removedMenuIds, id => Assert.DoesNotContain(data.Menus, menu => menu.Id == id));
        Assert.DoesNotContain(1761400000000022138L, data.SelfServiceMenuIds);

        long[] leavePermissionIds =
        [
            1761400000000022189L, 1761400000000022190L, 1761400000000022191L,
            1761400000000022192L, 1761400000000022193L, 1761400000000022194L
        ];
        Assert.All(leavePermissionIds, id =>
        {
            Assert.Contains(data.Menus, menu => menu.Id == id && menu.Type == "F");
            Assert.Contains(id, data.SelfServiceMenuIds);
        });

        Assert.True(data.DictTypes.Single(dictType => dictType.Type == "leave_type").Demo);
        Assert.All(data.DictData.Where(dictData => dictData.Type == "leave_type"),
            dictData => Assert.True(dictData.Demo));

        // 平台能力菜单与字典不属于演示数据
        Assert.False(data.Menus.Single(menu => menu.Id == 1761400000000022120L).Demo);
        Assert.False(data.DictTypes.Single(dictType => dictType.Type == "wf_task_status").Demo);
    }

    [Fact]
    public async Task 示例流程被逻辑删除后重新导入应恢复()
    {
        using var db = new WorkflowSeedDatabase();
        var contributor = new WorkflowInstallSeedContributor();

        var first = await contributor.SeedDemoAsync(db.Seed, CancellationToken.None);
        Assert.Contains("已就绪", first ?? string.Empty);
        Assert.Contains("新增", first ?? string.Empty);

        // 幂等：重复导入既不再新增，也不改写已有演示行
        Assert.Equal("工作流演示数据已存在", await contributor.SeedDemoAsync(db.Seed, CancellationToken.None));

        // 模拟用户删除示例流程（定义/节点/跳转均为逻辑删除）
        await db.Fsql.Update<FlowDefinition>().DisableGlobalFilter().Set(d => d.DelFlag, "1")
            .Where(d => d.Id == 1761900000000001001L).ExecuteAffrowsAsync();
        await db.Fsql.Update<FlowNode>().DisableGlobalFilter().Set(n => n.DelFlag, "1")
            .Where(n => n.DefinitionId == 1761900000000001001L).ExecuteAffrowsAsync();
        await db.Fsql.Update<FlowSkip>().DisableGlobalFilter().Set(s => s.DelFlag, "1")
            .Where(s => s.DefinitionId == 1761900000000001001L).ExecuteAffrowsAsync();
        await db.Fsql.Delete<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>()
            .Where(scope => scope.ResourceType == WorkflowResourceAccess.DefinitionType
                            && scope.ResourceId == 1761900000000001001L)
            .ExecuteAffrowsAsync();

        // 显式导入应恢复，而不是固定主键重复插入
        var second = await contributor.SeedDemoAsync(db.Seed, CancellationToken.None);
        Assert.Contains("已就绪", second ?? string.Empty);
        Assert.Contains("恢复", second ?? string.Empty);
        Assert.NotNull(await db.Fsql.Select<FlowDefinition>().Where(d => d.Id == 1761900000000001001L).FirstAsync());
        Assert.Equal(4L, await db.Fsql.Select<FlowNode>().Where(n => n.DefinitionId == 1761900000000001001L).CountAsync());
        Assert.Equal(4L, await db.Fsql.Select<FlowSkip>().Where(s => s.DefinitionId == 1761900000000001001L).CountAsync());
        var scope = await db.Fsql
            .Select<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>()
            .Where(item => item.ResourceType == WorkflowResourceAccess.DefinitionType
                           && item.ResourceId == 1761900000000001001L)
            .FirstAsync();
        Assert.NotNull(scope);
        Assert.Equal(MudAdmin.Api.Contracts.Security.ResourceAuthorization.ResourceGrantSubjects.Everyone,
            scope.SubjectType);
        Assert.Equal(0, scope.SubjectId);
        Assert.Equal(WorkflowResourceAccess.StartBit, scope.Actions);
    }

    [Fact]
    public void 声明数据_应通过种子校验()
    {
        var contributor = new WorkflowInstallSeedContributor();
        var data = contributor.GetSeedData();

        var result = InstallSeedValidator.Validate([new SeedBundle("Workflow", data, contributor.IdRange)]);

        Assert.Empty(result.Errors);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("未在 ID 段分配表登记"));
    }

    [Fact]
    public void 声明数据_应声明模块ID段且数据全部在段内()
    {
        var contributor = new WorkflowInstallSeedContributor();
        var data = contributor.GetSeedData();
        var range = contributor.IdRange;

        Assert.NotNull(range);
        Assert.All(data.Menus, menu => Assert.InRange(menu.Id, range!.MenuFrom, range.MenuTo - 1));
        Assert.All(data.DictTypes, dictType => Assert.InRange(dictType.Id, range!.DictFrom, range.DictTo - 1));
        Assert.All(data.DictData, dictData => Assert.InRange(dictData.Id, range!.DictFrom, range.DictTo - 1));
    }

    [Fact]
    public void 声明数据_包含工作流菜单字典与自助范围()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();

        Assert.Contains(data.Menus, menu => menu.Id == 1761400000000022116L);
        Assert.Contains(data.Menus, menu => menu.Perms == "workflow:task:edit");
        Assert.Equal(13, data.DictTypes.Count);
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "leave_type");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_event_wait_status");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_event_type");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_task_scope");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_activity_status");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_form_publish_status");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_trigger_source");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_connector_credential");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_trigger_record_status");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_print_engine");
        Assert.Contains(1761400000000022160L, data.SelfServiceMenuIds);
        Assert.Contains(1761400000000022179L, data.SelfServiceMenuIds);
        Assert.Contains(1761400000000022178L, data.SelfServiceMenuIds);
    }

    [Fact]
    public void 自助入口及按钮父菜单_应全部属于业务域()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();
        var byId = data.Menus.ToDictionary(menu => menu.Id);

        Assert.DoesNotContain(1761400000000022116L, data.SelfServiceMenuIds);
        Assert.All(data.SelfServiceMenuIds, id =>
        {
            var menu = byId[id];
            if (menu.Type == "F")
            {
                menu = byId[menu.ParentId];
            }
            Assert.Equal(MenuSeed.BizDomain, menu.Domain);
        });
    }

    [Fact]
    public void 声明数据_不向核心声明菜单之外的配置()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();

        Assert.Empty(data.Configs);
    }

    [Fact]
    public void 菜单树_应按分组目录组织且隐藏页留在工作流根下()
    {
        var menus = new WorkflowInstallSeedContributor().GetSeedData().Menus;
        long ParentOf(long id) => menus.Single(menu => menu.Id == id).ParentId;

        Assert.Equal(1761400000000022116L, ParentOf(1761400000000022201L));
        Assert.Equal(1761400000000022116L, ParentOf(1761400000000022202L));
        Assert.Equal(1761400000000022116L, ParentOf(1761400000000022130L));
        Assert.Equal(1761400000000022116L, ParentOf(1761400000000022203L));

        Assert.Equal(1761400000000022201L, ParentOf(1761400000000022120L));
        Assert.Equal(1761400000000022201L, ParentOf(1761400000000022122L));
        Assert.Equal(1761400000000022202L, ParentOf(1761400000000022170L));
        Assert.Equal(1761400000000022202L, ParentOf(1761400000000022185L));
        Assert.Equal(1761400000000022130L, ParentOf(1761400000000022121L));
        Assert.Equal(1761400000000022130L, ParentOf(1761400000000022131L));
        Assert.Equal(1761400000000022130L, ParentOf(1761400000000022161L));
        Assert.Equal(1761400000000022130L, ParentOf(1761400000000022340L));
        Assert.Equal(1761400000000022203L, ParentOf(1761400000000022310L));
        Assert.Equal(1761400000000022203L, ParentOf(1761400000000022301L));

        // 隐藏页留在工作流根下
        Assert.Equal(1761400000000022116L, ParentOf(1761400000000022200L));
        Assert.Equal(1761400000000022116L, ParentOf(1761400000000022171L));
        Assert.Equal(1761400000000022116L, ParentOf(1761400000000022184L));

        var batch = menus.Single(menu => menu.Id == 1761400000000022168L);
        Assert.Equal(1761400000000022119L, batch.ParentId);
        Assert.Equal("workflow:task:batch", batch.Perms);
    }
}
