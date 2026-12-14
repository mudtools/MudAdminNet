using MudAdmin.Infrastructure.Abstractions.Install;

namespace MudAdmin.Modules.OrgSync.Install;

/// <summary>组织同步菜单与按钮种子；运行期只缺补，不覆盖用户修改。</summary>
public sealed class OrgSyncInstallSeedContributor : IInstallSeedContributor
{
    public string ModuleName => "OrgSync";

    public int Order => 110;

    /// <summary>模块主键段：管理域菜单/按钮占用 17614000000000220xxx~240xxx（每块 1000）。</summary>
    public SeedIdRange? IdRange => new(1761400000000022000L, 1761400000000024000L,
        InstallSeedIdRanges.ModuleDictStart + 2000L, InstallSeedIdRanges.ModuleDictStart + 3000L);

    public ModuleSeedData GetSeedData() => new(BuildMenus(), [], [], [], []);

    /// <summary>组织同步无自有表种子数据，仅声明菜单。</summary>
    public Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
        => Task.FromResult<string?>(null);

    private static List<MenuSeed> BuildMenus()
    {
        const long root = 1761400000000022000L;
        const long sourceMenu = 1761400000000022001L;
        const long runMenu = 1761400000000022002L;
        const long itemLogMenu = 1761400000000022003L;

        var menus = new List<MenuSeed>
        {
            new(root, 0, "组织同步", 9, "M", "org-sync", null, null, "mdi:sync",
                I18nKey: "menu.orgSync.root"),
            new(sourceMenu, root, "同步源", 1, "C", "source", "org-sync/source/index", "system:orgSync:list",
                "mdi:source-branch", I18nKey: "menu.orgSync.source"),
            new(runMenu, root, "同步记录", 2, "C", "run", "org-sync/run/index", "system:orgSync:list",
                "mdi:history", I18nKey: "menu.orgSync.run"),
            new(itemLogMenu, root, "异常明细", 3, "C", "item-log", "org-sync/item-log/index",
                "system:orgSync:list", "mdi:alert-circle-outline", I18nKey: "menu.orgSync.itemLog")
        };

        void Button(long id, long parentId, string name, string permission, int order)
            => menus.Add(new MenuSeed(id, parentId, name, order, "F", string.Empty, null, permission, "#"));

        Button(1761400000000022101L, sourceMenu, "新增或修改同步源", "system:orgSync:edit", 1);
        Button(1761400000000022102L, sourceMenu, "删除同步源", "system:orgSync:remove", 2);
        Button(1761400000000022103L, sourceMenu, "执行同步（含探针与干跑）", "system:orgSync:run", 3);

        return menus;
    }
}
