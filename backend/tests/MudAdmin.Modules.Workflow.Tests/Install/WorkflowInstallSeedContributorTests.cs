using FreeSql;

using MudAdmin.Infrastructure.Install;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Install;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Tests.Install;

/// <summary>工作流模块声明的安装种子完整性。</summary>
public sealed class WorkflowInstallSeedContributorTests
{
    [Fact]
    public void 请假示例菜单应已移除_接口权限与演示字典仍保留()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();
        long[] removedMenuIds =
        [
            1761400000000011638L, // 请假申请（示例）
            1761400000000011639L, 1761400000000011640L, 1761400000000011641L,
            1761400000000011642L, 1761400000000011643L // 旧请假按钮
        ];

        // 请假示例菜单不再声明，避免业务端出现示例入口
        Assert.All(removedMenuIds, id => Assert.DoesNotContain(data.Menus, menu => menu.Id == id));
        Assert.DoesNotContain(1761400000000011638L, data.SelfServiceMenuIds);

        long[] leavePermissionIds =
        [
            1761400000000011689L, 1761400000000011690L, 1761400000000011691L,
            1761400000000011692L, 1761400000000011693L, 1761400000000011694L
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
        Assert.False(data.Menus.Single(menu => menu.Id == 1761400000000011620L).Demo);
        Assert.False(data.DictTypes.Single(dictType => dictType.Type == "wf_task_status").Demo);
    }

    [Fact]
    public async Task 示例流程被逻辑删除后重新导入应恢复()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"mudadmin-wf-seed-{Guid.NewGuid():N}.db");
        var fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={databasePath}")
            .UseAutoSyncStructure(false)
            .Build();
        fsql.ConfigureEntityMappings(
            typeof(MudAdmin.Persistence.FreeSql.Persistence.EntityMappings.SystemEntityMappings).Assembly,
            typeof(WorkflowInstallSeedContributor).Assembly);
        fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        fsql.CodeFirst.SyncStructure(typeof(FlowDefinition), typeof(FlowNode), typeof(FlowSkip),
            typeof(MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant));

        try
        {
            var contributor = new WorkflowInstallSeedContributor();
            var seed = new FreeSqlSeedDataAccess(fsql);
            Assert.Equal("请假示例流程已创建", await contributor.SeedDemoAsync(seed, CancellationToken.None));

            // 模拟用户删除示例流程（定义/节点/跳转均为逻辑删除）
            await fsql.Update<FlowDefinition>().DisableGlobalFilter().Set(d => d.DelFlag, "1")
                .Where(d => d.Id == 900001L).ExecuteAffrowsAsync();
            await fsql.Update<FlowNode>().DisableGlobalFilter().Set(n => n.DelFlag, "1")
                .Where(n => n.DefinitionId == 900001L).ExecuteAffrowsAsync();
            await fsql.Update<FlowSkip>().DisableGlobalFilter().Set(s => s.DelFlag, "1")
                .Where(s => s.DefinitionId == 900001L).ExecuteAffrowsAsync();
            await fsql.Delete<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>()
                .Where(scope => scope.ResourceType == WorkflowResourceAccess.DefinitionType
                                && scope.ResourceId == 900001L)
                .ExecuteAffrowsAsync();

            // 显式导入应恢复，而不是固定主键重复插入
            Assert.Contains("已就绪", await contributor.SeedDemoAsync(seed, CancellationToken.None));
            Assert.NotNull(await fsql.Select<FlowDefinition>().Where(d => d.Id == 900001L).FirstAsync());
            Assert.Equal(4L, await fsql.Select<FlowNode>().Where(n => n.DefinitionId == 900001L).CountAsync());
            Assert.Equal(4L, await fsql.Select<FlowSkip>().Where(s => s.DefinitionId == 900001L).CountAsync());
            var scope = await fsql
                .Select<MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization.ResourceGrant>()
                .Where(item => item.ResourceType == WorkflowResourceAccess.DefinitionType
                               && item.ResourceId == 900001L)
                .FirstAsync();
            Assert.NotNull(scope);
            Assert.Equal(MudAdmin.Api.Contracts.Security.ResourceAuthorization.ResourceGrantSubjects.Everyone,
                scope.SubjectType);
            Assert.Equal(0, scope.SubjectId);
            Assert.Equal(WorkflowResourceAccess.StartBit, scope.Actions);
        }
        finally
        {
            fsql.Dispose();
            try
            {
                File.Delete(databasePath);
            }
            catch (IOException)
            {
            }
        }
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
    public void 声明数据_应声明源端既有ID段且数据全部在段内()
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

        Assert.Contains(data.Menus, menu => menu.Id == 1761400000000011616L);
        Assert.Contains(data.Menus, menu => menu.Perms == "workflow:task:edit");
        Assert.Equal(9, data.DictTypes.Count);
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "leave_type");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_form_publish_status");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_trigger_source");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_connector_credential");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_trigger_record_status");
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "wf_print_engine");
        Assert.Contains(1761400000000011660L, data.SelfServiceMenuIds);
        Assert.Contains(1761400000000011679L, data.SelfServiceMenuIds);
        Assert.Contains(1761400000000011678L, data.SelfServiceMenuIds);
    }

    [Fact]
    public void 自助入口及按钮父菜单_应全部属于业务域()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();
        var byId = data.Menus.ToDictionary(menu => menu.Id);

        Assert.DoesNotContain(1761400000000011616L, data.SelfServiceMenuIds);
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

        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011701L));
        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011702L));
        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011630L));
        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011703L));

        Assert.Equal(1761400000000011701L, ParentOf(1761400000000011620L));
        Assert.Equal(1761400000000011701L, ParentOf(1761400000000011622L));
        Assert.Equal(1761400000000011702L, ParentOf(1761400000000011670L));
        Assert.Equal(1761400000000011702L, ParentOf(1761400000000011685L));
        Assert.Equal(1761400000000011630L, ParentOf(1761400000000011621L));
        Assert.Equal(1761400000000011630L, ParentOf(1761400000000011631L));
        Assert.Equal(1761400000000011630L, ParentOf(1761400000000011661L));
        Assert.Equal(1761400000000011630L, ParentOf(1761400000000011840L));
        Assert.Equal(1761400000000011703L, ParentOf(1761400000000011810L));
        Assert.Equal(1761400000000011703L, ParentOf(1761400000000011801L));

        // 隐藏页留在工作流根下
        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011700L));
        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011671L));
        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011684L));

        var batch = menus.Single(menu => menu.Id == 1761400000000011668L);
        Assert.Equal(1761400000000011619L, batch.ParentId);
        Assert.Equal("workflow:task:batch", batch.Perms);
    }
}
