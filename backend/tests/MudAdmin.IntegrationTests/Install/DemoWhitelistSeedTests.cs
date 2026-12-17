using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.DocumentLibrary.Install;
using MudAdmin.Modules.Workflow.Install;
using MudAdmin.Seeding;

namespace MudAdmin.IntegrationTests.Install;

/// <summary>
/// 白名单域不变量：共享账号按拍板只用管理端登录，白名单每个权限码都必须命中 Domain=admin 的种子菜单。
/// 只命中业务域的权限码对管理端会话不可见（LoginUserBuilder 按客户端域过滤）、前端也无对应页面，属“授权空气”；
/// 新增展示能力时误加跨域权限点会被此断言拦下。
/// </summary>
[Trait("Category", "Component")]
public sealed class DemoWhitelistSeedTests
{
    private static IEnumerable<MenuSeed> AdminSeedMenus()
    {
        var menus = new List<MenuSeed>();
        menus.AddRange(InstallSeedData.Menus);
        foreach (var contributor in Contributors())
        {
            menus.AddRange(contributor.GetSeedData().Menus);
        }

        return menus.Where(menu => menu.Domain == MenuSeed.AdminDomain);
    }

    private static IEnumerable<IInstallSeedContributor> Contributors() =>
    [
        new WorkflowInstallSeedContributor(),
        new DocumentLibraryInstallSeedContributor(TimeProvider.System)
    ];

    [Fact]
    public void 白名单权限码全部命中管理域种子菜单()
    {
        var adminPerms = AdminSeedMenus()
            .Select(menu => menu.Perms)
            .Where(perms => !string.IsNullOrWhiteSpace(perms))
            .Select(perms => perms!)
            .ToHashSet(StringComparer.Ordinal);

        var missing = InstallSeedData.DemoViewerMenuPerms
            .Where(perms => !adminPerms.Contains(perms))
            .ToList();

        Assert.True(missing.Count == 0,
            $"白名单存在管理端不可装配的权限码：{string.Join("、", missing)}");
    }
}
