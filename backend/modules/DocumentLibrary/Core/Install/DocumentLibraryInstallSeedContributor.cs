using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Modules.DocumentLibrary.Install;

/// <summary>文档中心菜单、按钮与内置分类种子；运行期只缺补，不覆盖用户修改。</summary>
public sealed class DocumentLibraryInstallSeedContributor(TimeProvider timeProvider) : IInstallSeedContributor
{
    public string ModuleName => "DocumentLibrary";

    public int Order => 120;

    /// <summary>
    /// 文档中心主键段：菜单/按钮占管理域 1761400000000020xxx 与业务域 1761400000000021xxx 两个 1000 块，
    /// 字典段含 document_status 与 document_access_action。显式登记后安装向导不再告警"模块未在 ID 段分配表登记"。
    /// </summary>
    public SeedIdRange? IdRange => new(1761400000000020000L, 1761400000000022000L,
        InstallSeedIdRanges.ModuleDictStart, InstallSeedIdRanges.ModuleDictStart + 1000L);

    public ModuleSeedData GetSeedData() =>
        new(BuildMenus(), BuildDictTypes(), BuildDictData(), [], []);

    private static List<DictTypeSeed> BuildDictTypes() =>
    [
        new(1761602000000000000L, "文档状态", "document_status"),
        new(1761602000000000001L, "文档访问动作", "document_access_action")
    ];

    private static List<DictDataSeed> BuildDictData() =>
    [
        new(1761602000000000100L, "document_status", "草稿", "Draft", 1, "info"),
        new(1761602000000000101L, "document_status", "已发布", "Published", 2, "success"),
        new(1761602000000000102L, "document_status", "已归档", "Archived", 3, "warning"),
        new(1761602000000000110L, "document_access_action", "预览", "Preview", 1, "primary"),
        new(1761602000000000111L, "document_access_action", "下载", "Download", 2, "success"),
        new(1761602000000000112L, "document_access_action", "分享预览", "SharePreview", 3, "warning"),
        new(1761602000000000113L, "document_access_action", "分享下载", "ShareDownload", 4, "danger"),
        new(1761602000000000114L, "document_access_action", "AI 读取", "AiRead", 5, "info")
    ];

    public async Task<string?> SeedAsync(ISeedDataAccess seed, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var categories = BuildCategories(now);
        var ids = categories.Select(a => a.Id).ToArray();
        var existing = await seed.QueryAsync<DocumentCategory>(
            a => ids.Contains(a.Id), includeDeleted: true, ct: cancellationToken);
        var existingById = existing.ToDictionary(a => a.Id);
        var missing = categories.Where(a => !existingById.ContainsKey(a.Id)).ToArray();
        if (missing.Length > 0)
        {
            await seed.InsertAsync(missing, cancellationToken);
        }

        // 内置分类只读（前端不可编辑），历史库可能缺图标：仅在图标为空时补齐，不覆盖已有配置。
        var iconFilled = 0;
        foreach (var category in categories)
        {
            if (category.Icon is null || !existingById.TryGetValue(category.Id, out var row)
                || !string.IsNullOrWhiteSpace(row.Icon))
            {
                continue;
            }

            iconFilled += await seed.UpdateAsync<DocumentCategory>(
                a => a.Id == category.Id && (a.Icon == null || a.Icon == ""),
                u => u.Set(a => a.Icon, category.Icon),
                includeDeleted: true,
                ct: cancellationToken);
        }

        return $"文档中心内置分类新增 {missing.Length} 个、补齐图标 {iconFilled} 个";
    }

    private static List<MenuSeed> BuildMenus()
    {
        const long root = 1761400000000020000L;
        const long documentMenu = 1761400000000020001L;
        const long categoryMenu = 1761400000000020002L;
        const long tagMenu = 1761400000000020003L;
        const long recycleMenu = 1761400000000020004L;
        const long permissionMenu = 1761400000000020005L;
        const long shareMenu = 1761400000000020006L;
        const long reportMenu = 1761400000000020007L;
        const long accessLogMenu = 1761400000000020008L;
        const long bizRoot = 1761400000000021000L;
        const long bizMineMenu = 1761400000000021101L;
        const long bizSharedMenu = 1761400000000021102L;
        const long bizRecentMenu = 1761400000000021103L;
        const long bizFavoriteMenu = 1761400000000021104L;
        const long bizRecycleMenu = 1761400000000021105L;
        var menus = new List<MenuSeed>
        {
            new(root, 0, "文档中心", 30, "M", "document", null, null, "mdi:file-document-outline", I18nKey: "menu.document.root", Group: "business"),
            new(documentMenu, root, "文档管理", 1, "C", "list", "document/list/index", "document:list",
                "mdi:file-document-multiple-outline", I18nKey: "menu.document.list"),
            new(categoryMenu, root, "文档分类", 2, "C", "category", "document/category/index",
                "document:category:list", "mdi:folder-multiple-outline", I18nKey: "menu.document.category"),
            new(tagMenu, root, "文档标签", 3, "C", "tag", "document/tag/index", "document:tag:list",
                "mdi:tag-multiple-outline", I18nKey: "menu.document.tag"),
            new(recycleMenu, root, "回收站", 4, "C", "recycle", "document/recycle/index",
                "document:recycle:list", "mdi:delete-restore", I18nKey: "menu.document.recycle"),
            new(permissionMenu, root, "文档授权", 5, "C", "permission", "document/permission/index",
                "document:permission:list", "mdi:shield-account-outline", I18nKey: "menu.document.permission"),
            new(shareMenu, root, "分享管理", 6, "C", "share", "document/share/index",
                "document:share:list", "mdi:share-variant-outline", I18nKey: "menu.document.share"),
            new(reportMenu, root, "文档统计", 7, "C", "report", "document/report/index",
                "document:report:view", "mdi:chart-box-outline", I18nKey: "menu.document.report"),
            new(accessLogMenu, root, "访问日志", 8, "C", "access-log", "document/access-log/index",
                "document:access-log:list", "mdi:history", I18nKey: "menu.document.accessLog"),
            new(bizRoot, 0, "文档中心", 10, "M", "document", null, null,
                "mdi:file-document-multiple-outline", Domain: MenuSeed.BizDomain, I18nKey: "menu.document.root"),
            new(bizMineMenu, bizRoot, "我的文档", 1, "C", "mine", "document/list/index", "document:list",
                "mdi:file-document-outline", Domain: MenuSeed.BizDomain, Mobile: true, I18nKey: "menu.biz.document.mine"),
            new(bizSharedMenu, bizRoot, "共享给我", 2, "C", "shared", "document/shared/index",
                "document:list", "mdi:account-multiple-outline", Domain: MenuSeed.BizDomain, I18nKey: "menu.biz.document.shared"),
            new(bizRecentMenu, bizRoot, "最近访问", 3, "C", "recent", "document/recent/index",
                "document:list", "mdi:history", Domain: MenuSeed.BizDomain, I18nKey: "menu.biz.document.recent"),
            new(bizFavoriteMenu, bizRoot, "我的收藏", 4, "C", "favorite", "document/favorite/index",
                "document:list", "mdi:star-outline", Domain: MenuSeed.BizDomain, I18nKey: "menu.biz.document.favorite"),
            new(bizRecycleMenu, bizRoot, "我的回收站", 5, "C", "recycle", "document/recycle/index",
                "document:recycle:list", "mdi:delete-restore", Domain: MenuSeed.BizDomain, I18nKey: "menu.biz.document.recycle")
        };

        void Button(long id, long parentId, string name, string permission, int order)
            => menus.Add(new MenuSeed(id, parentId, name, order, "F", string.Empty, null, permission, "#"));

        Button(1761400000000020101L, documentMenu, "上传文档", "document:document:upload", 1);
        Button(1761400000000020102L, documentMenu, "编辑文档", "document:document:edit", 2);
        Button(1761400000000020103L, documentMenu, "删除文档", "document:document:remove", 3);
        Button(1761400000000020104L, documentMenu, "预览文档", "document:document:preview", 4);
        Button(1761400000000020105L, documentMenu, "下载文档", "document:document:download", 5);
        Button(1761400000000020106L, documentMenu, "分享文档", "document:document:share", 6);
        Button(1761400000000020107L, documentMenu, "发布文档", "document:document:publish", 7);
        Button(1761400000000020108L, documentMenu, "归档文档", "document:document:archive", 8);
        Button(1761400000000020201L, categoryMenu, "新增分类", "document:category:add", 1);
        Button(1761400000000020202L, categoryMenu, "修改分类", "document:category:edit", 2);
        Button(1761400000000020203L, categoryMenu, "删除分类", "document:category:remove", 3);
        Button(1761400000000020301L, tagMenu, "新增标签", "document:tag:add", 1);
        Button(1761400000000020302L, tagMenu, "修改标签", "document:tag:edit", 2);
        Button(1761400000000020303L, tagMenu, "删除标签", "document:tag:remove", 3);
        Button(1761400000000020401L, recycleMenu, "恢复文档", "document:recycle:restore", 1);
        Button(1761400000000020402L, recycleMenu, "彻底删除文档", "document:recycle:purge", 2);
        Button(1761400000000020501L, permissionMenu, "设置文档授权", "document:permission:set", 1);
        Button(1761400000000020601L, shareMenu, "取消分享", "document:share:cancel", 1);
        Button(1761400000000020602L, shareMenu, "删除分享", "document:share:remove", 2);
        Button(1761400000000020603L, shareMenu, "续期或重生成分享", "document:share:renew", 3);

        // 业务端按钮：权限码按会话客户端域隔离（LoginUserBuilder 只收集当前端域的菜单权限），
        // 业务域若不声明按钮，就只剩菜单上的 document:list / document:recycle:list，
        // 业务端页面的上传/下载/预览/编辑/删除/分享/恢复/彻底删除会全部被权限过滤器拒成 403「没有访问权限」。
        // 域/移动端标记由 InstallSeedWriter.InheritButtonBoundary 从父菜单继承。
        Button(1761400000000021111L, bizMineMenu, "上传文档", "document:document:upload", 1);
        Button(1761400000000021112L, bizMineMenu, "编辑文档", "document:document:edit", 2);
        Button(1761400000000021113L, bizMineMenu, "删除文档", "document:document:remove", 3);
        Button(1761400000000021114L, bizMineMenu, "预览文档", "document:document:preview", 4);
        Button(1761400000000021115L, bizMineMenu, "下载文档", "document:document:download", 5);
        Button(1761400000000021116L, bizMineMenu, "分享文档", "document:document:share", 6);
        Button(1761400000000021121L, bizSharedMenu, "预览文档", "document:document:preview", 1);
        Button(1761400000000021122L, bizSharedMenu, "下载文档", "document:document:download", 2);
        Button(1761400000000021131L, bizRecentMenu, "预览文档", "document:document:preview", 1);
        Button(1761400000000021132L, bizRecentMenu, "下载文档", "document:document:download", 2);
        Button(1761400000000021141L, bizFavoriteMenu, "预览文档", "document:document:preview", 1);
        Button(1761400000000021142L, bizFavoriteMenu, "下载文档", "document:document:download", 2);
        Button(1761400000000021151L, bizRecycleMenu, "恢复文档", "document:recycle:restore", 1);
        Button(1761400000000021152L, bizRecycleMenu, "彻底删除文档", "document:recycle:purge", 2);
        return menus;
    }

    private static DocumentCategory[] BuildCategories(DateTime nowUtc) =>
    [
        Category(1762300000000003000L, 0, "OFFICE", "办公文档", 1, "mdi:briefcase-outline", nowUtc),
        Category(1762300000000003001L, 1762300000000003000L, "WORD", "Word", 1, "mdi:file-word-outline",
            nowUtc),
        Category(1762300000000003002L, 1762300000000003000L, "EXCEL", "Excel", 2, "mdi:file-excel-outline",
            nowUtc),
        Category(1762300000000003003L, 1762300000000003000L, "PPT", "PPT", 3, "mdi:file-powerpoint-outline",
            nowUtc),
        Category(1762300000000003004L, 0, "IMAGE", "图片", 2, "mdi:image-outline", nowUtc),
        Category(1762300000000003005L, 0, "PDF", "PDF", 3, "mdi:file-pdf-box", nowUtc),
        Category(1762300000000003006L, 0, "ARCHIVE", "压缩包", 4, "mdi:zip-box-outline", nowUtc),
        Category(1762300000000003007L, 0, "MEDIA", "音视频", 5, "mdi:multimedia", nowUtc),
        Category(1762300000000003008L, 0, "OTHER", "其他", 6, "mdi:file-question-outline", nowUtc)
    ];

    private static DocumentCategory Category(long id, long parentId, string code, string name, int sort,
        string icon, DateTime nowUtc) => new()
    {
        Id = id,
        ParentId = parentId,
        Code = code,
        Name = name,
        Icon = icon,
        Sort = sort,
        IsSystem = 1,
        CreateBy = SystemConstants.SuperAdminUserId,
        CreateDept = 1761000000000000103L,
        CreateTime = nowUtc,
        Version = 1
    };
}
