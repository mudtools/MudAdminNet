using MudAdmin.Infrastructure.Install;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Install;

namespace MudAdmin.Modules.Workflow.Tests.Install;

/// <summary>工作流模块声明的安装种子完整性。</summary>
public sealed class WorkflowInstallSeedContributorTests
{
    [Fact]
    public void 示例请假数据应标记为演示数据()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();
        long[] demoMenuIds =
        [
            1761400000000011638L, // 请假申请（示例）
            1761400000000011639L, 1761400000000011640L, 1761400000000011641L,
            1761400000000011642L, 1761400000000011643L // 请假按钮
        ];

        Assert.All(demoMenuIds, id => Assert.True(data.Menus.Single(menu => menu.Id == id).Demo));
        Assert.True(data.DictTypes.Single(dictType => dictType.Type == "leave_type").Demo);
        Assert.All(data.DictData.Where(dictData => dictData.Type == "leave_type"),
            dictData => Assert.True(dictData.Demo));

        // 平台能力菜单与字典不属于演示数据
        Assert.False(data.Menus.Single(menu => menu.Id == 1761400000000011620L).Demo);
        Assert.False(data.DictTypes.Single(dictType => dictType.Type == "wf_task_status").Demo);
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

        // 隐藏页留在工作流根下，请假示例归入业务域我的任务
        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011700L));
        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011671L));
        Assert.Equal(1761400000000011616L, ParentOf(1761400000000011684L));
        Assert.Equal(1761400000000011618L, ParentOf(1761400000000011638L));
        var leave = menus.Single(menu => menu.Id == 1761400000000011638L);
        Assert.Equal("请假申请（示例）", leave.Name);
        Assert.Equal(MenuSeed.BizDomain, leave.Domain);
        Assert.True(leave.Mobile);

        var batch = menus.Single(menu => menu.Id == 1761400000000011668L);
        Assert.Equal(1761400000000011619L, batch.ParentId);
        Assert.Equal("workflow:task:batch", batch.Perms);
    }
}
