using MudAdmin.Infrastructure.Install;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.Workflow.Install;

namespace MudAdmin.Modules.Workflow.Tests.Install;

/// <summary>工作流模块声明的安装种子完整性。</summary>
public sealed class WorkflowInstallSeedContributorTests
{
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
        Assert.Contains(1761400000000011678L, data.SelfServiceMenuIds);
    }

    [Fact]
    public void 声明数据_不向核心声明菜单之外的配置()
    {
        var data = new WorkflowInstallSeedContributor().GetSeedData();

        Assert.Empty(data.Configs);
    }
}
