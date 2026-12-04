using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Infrastructure.Install;
using MudAdmin.Modules.DocumentLibrary.Install;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

/// <summary>
/// 文档中心安装种子：菜单主键必须落在模块自己登记的段内。
/// 未声明 <see cref="IInstallSeedContributor.IdRange"/> 时安装向导会对每个模块刷一条
/// "模块 DocumentLibrary 未在 ID 段分配表登记"的告警（生产安装日志已出现 3 次）。
/// </summary>
public sealed class DocumentLibraryInstallSeedContributorTests
{
    private static DocumentLibraryInstallSeedContributor Create() => new(TimeProvider.System);

    [Fact]
    public void 声明数据_应通过种子校验且不再提示段未登记()
    {
        var contributor = Create();

        var result = InstallSeedValidator.Validate(
            [new SeedBundle(contributor.ModuleName, contributor.GetSeedData(), contributor.IdRange)]);

        Assert.Empty(result.Errors);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("未在 ID 段分配表登记"));
    }

    [Fact]
    public void 声明数据_菜单主键应全部落在登记段内()
    {
        var contributor = Create();
        var range = contributor.IdRange;

        Assert.NotNull(range);
        Assert.All(contributor.GetSeedData().Menus,
            menu => Assert.InRange(menu.Id, range!.MenuFrom, range.MenuTo - 1));
    }
}
