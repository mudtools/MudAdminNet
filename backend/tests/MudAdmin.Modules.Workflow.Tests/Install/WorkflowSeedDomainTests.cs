using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Install;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>工作流种子域归属：个人作业树归业务域并支持移动端，治理与设计树留在管理域。</summary>
public sealed class WorkflowSeedDomainTests
{
    private const long WorkflowDirId = 1761400000000011616L;
    private const long TaskDirId = 1761400000000011618L;

    private static ModuleSeedData Seeds() => new WorkflowInstallSeedContributor().GetSeedData();

    [Fact]
    public void 个人作业树全部为业务域移动菜单()
    {
        var menus = Seeds().Menus;
        var personal = menus.Where(menu => menu.ParentId == TaskDirId).ToList();

        Assert.NotEmpty(personal);
        Assert.All(personal, menu =>
        {
            Assert.Equal(MenuSeed.BizDomain, menu.Domain);
            Assert.True(menu.Mobile);
        });

        var taskRoot = Assert.Single(menus, menu => menu.Id == TaskDirId);
        Assert.Equal(MenuSeed.BizDomain, taskRoot.Domain);
        Assert.True(taskRoot.Mobile);
    }

    [Fact]
    public void 治理与设计树保持管理域且不复用移动标记()
    {
        var menus = Seeds().Menus;
        var governance = menus
            .Where(menu => menu.Id == WorkflowDirId || menu.ParentId == WorkflowDirId)
            .ToList();

        Assert.NotEmpty(governance);
        Assert.All(governance, menu =>
        {
            Assert.Equal(MenuSeed.AdminDomain, menu.Domain);
            Assert.False(menu.Mobile);
        });
    }
}
