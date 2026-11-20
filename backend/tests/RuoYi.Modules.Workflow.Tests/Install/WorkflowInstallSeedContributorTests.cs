using RuoYi.Infrastructure.Install;
using RuoYi.Modules.Workflow.Install;

namespace RuoYi.Modules.Workflow.Tests.Install;

/// <summary>工作流模块声明的安装种子完整性。</summary>
public sealed class WorkflowInstallSeedContributorTests
{
    [Fact]
    public void 声明数据_应通过种子校验()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();

        var result = InstallSeedValidator.Validate([new SeedBundle("Workflow", data)]);

        Assert.Empty(result.Errors);
    }

    [Fact]
    public void 声明数据_包含工作流菜单字典与自助范围()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();

        Assert.Contains(data.Menus, menu => menu.Id == 1761400000000011616L);
        Assert.Contains(data.Menus, menu => menu.Perms == "workflow:task:edit");
        Assert.Equal(4, data.DictTypes.Count);
        Assert.Contains(data.DictTypes, dictType => dictType.Type == "leave_type");
        Assert.Contains(1761400000000011660L, data.SelfServiceMenuIds);
    }

    [Fact]
    public void 声明数据_不向核心声明菜单之外的配置()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();

        Assert.Empty(data.Configs);
    }
}
