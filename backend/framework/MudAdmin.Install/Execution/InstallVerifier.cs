using Microsoft.Extensions.Logging;

using MudAdmin.Domain.System;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Install;

/// <summary>
/// 安装后自检：数据完整性用运行期容器里的 IFreeSql 校验（证明"装完就能用的那套连接"真的可用），
/// 而不是安装期的临时实例。热加载未生效时退回安装期实例，并在结果里如实标注需重启。
/// </summary>
public sealed partial class InstallVerifier(InstallRuntimeScope runtimeScope, InstallDatabaseProvisioner provisioner,
    InstallProbeService probeService, ModuleSeedSynchronizer seedSynchronizer, StartupDataSynchronizer startupSynchronizer,
    ILogger<InstallVerifier> logger)
{
    /// <summary>执行启动数据同步 + 数据/向量/缓存自检，返回面向客户的中文摘要。</summary>
    public async Task<string> VerifyAsync(InstallRunContext context, CancellationToken cancellationToken)
    {
        var spec = context.Spec;
        // 复用部署配置时运行期连接本来就指向新库；写文件时以热加载结果为准
        var runtimeWired = context.UseCurrentConfig || context.ReloadOk;
        if (!runtimeWired)
        {
            Log.LogRestartNeeded(logger);
        }

        // 启动期动作补跑：HostedService 在安装前已因"无连接/未安装"退出，装完不会再跑。
        // 必须先同步成功再写安装标记，避免其它进程把尚未同步完成的库识别为已安装。
        if (runtimeWired && !await startupSynchronizer.SyncAsync("install", disableOrphanedMenus: false,
                requireInstalled: false, cancellationToken))
        {
            throw new InstallStepException("verify", "安装后启动数据同步未通过",
                "请重试安装；若仍失败，请下载安装日志并联系技术支持。");
        }

        using var session = runtimeWired ? runtimeScope.OpenSession() : null;
        using var installSql = runtimeWired ? null : provisioner.OpenInstallDatabase(spec.Database);
        IFreeSql fsql;
        if (session is null)
        {
            fsql = installSql!;
        }
        else
        {
            try
            {
                // 首次解析会真正建连（AutoSyncStructure 生效），失败即"装完也用不了"，按自检失败上报
                fsql = session.Database;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InstallStepException("verify", "安装后自检未通过：运行期数据库连接不可用",
                    "请确认数据库连接配置正确后重试；若配置无误，请下载安装日志并联系技术支持。", ex);
            }
        }

        var detail = await VerifyDataAsync(fsql, spec, session, cancellationToken);
        return runtimeWired ? $"{detail}；运行期容器自检通过" : $"{detail}；运行期连接未切换，需重启服务后生效";
    }

    private async Task<string> VerifyDataAsync(IFreeSql fsql, InstallSpec spec, InstallRuntimeSession? session,
        CancellationToken cancellationToken)
    {
        // 声明了 PgVector 就必须真的可用：避免"装完静默降级"为内置存储
        if (string.Equals(spec.VectorStore.Provider, AiVectorStoreOptions.PgVector, StringComparison.Ordinal))
        {
            var vector = await probeService.ProbeVectorStoreAsync(spec.Database, spec.VectorStore, cancellationToken);
            if (!vector.Success)
            {
                throw new InstallStepException("verify", $"安装后自检未通过：PgVector 不可用（{vector.Message}）",
                    vector.Advice);
            }
        }

        // 期望集合按本次是否写入演示数据推导：关闭演示时演示菜单/字典不算"缺失"，
        // 但下面会反向检查目标库，防止同一失败目标从 true 切成 false 后残留演示内容却假报成功。
        var bundles = seedSynchronizer.BuildBundles(spec.DemoData);
        var demoBundles = seedSynchronizer.BuildBundles(true);
        var demoMenuIds = demoBundles.SelectMany(bundle => bundle.Data.Menus)
            .Where(menu => menu.Demo).Select(menu => menu.Id).Distinct().ToList();
        var demoDictTypes = demoBundles.SelectMany(bundle => bundle.Data.DictTypes)
            .Where(dictType => dictType.Demo).Select(dictType => dictType.Type).Distinct().ToList();
        var demoUserIds = InstallSeedData.DemoUsers.Select(user => user.Id).Distinct().ToList();
        var expectedMenuIds = bundles.SelectMany(bundle => bundle.Data.Menus).Select(menu => menu.Id).Distinct().ToList();
        var expectedDictTypes = bundles.SelectMany(bundle => bundle.Data.DictTypes)
            .Select(dictType => dictType.Type).Distinct().ToList();
        var expectedConfigKeys = bundles.SelectMany(bundle => bundle.Data.Configs).Select(config => config.Key).Distinct().ToList();
        var expectedDictData = bundles
            .SelectMany(bundle => bundle.Data.DictData)
            .Select(dictData => (dictData.Type, dictData.Value))
            .Distinct()
            .ToList();
        var expectedPerms = bundles
            .SelectMany(bundle => bundle.Data.Menus)
            .Where(menu => !string.IsNullOrWhiteSpace(menu.Perms))
            .Select(menu => menu.Perms!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var expectedSelfServiceMenuIds = bundles
            .SelectMany(bundle => bundle.Data.SelfServiceMenuIds)
            .Distinct()
            .ToList();

        var menuCount = await fsql.Select<SysMenu>().CountAsync(cancellationToken);
        var postCount = await fsql.Select<SysPost>().CountAsync(cancellationToken);
        var adminUserName = await fsql.Select<SysUser>()
            .Where(user => user.UserId == SystemConstants.SuperAdminUserId)
            .FirstAsync(user => user.UserName, cancellationToken);
        var adminPostAssigned = await fsql.Select<SysUserPost>()
            .Where(userPost => userPost.UserId == SystemConstants.SuperAdminUserId
                               && userPost.PostId == InstallSeedData.DefaultPostId)
            .AnyAsync(cancellationToken);
        var clientIds = InstallSeedData.Clients.Select(client => client.Id).ToArray();
        var existingClientIds = await fsql.Select<SysClient>()
            .Where(client => clientIds.Contains(client.Id))
            .ToListAsync(client => client.Id, cancellationToken);
        var existingDemoUserIds = await fsql.Select<SysUser>()
            .DisableGlobalFilter()
            .Where(user => demoUserIds.Contains(user.UserId))
            .ToListAsync(user => user.UserId, cancellationToken);
        var existingDemoMenuIds = await fsql.Select<SysMenu>()
            .Where(menu => demoMenuIds.Contains(menu.MenuId))
            .ToListAsync(menu => menu.MenuId, cancellationToken);
        var existingDemoDictTypes = await fsql.Select<SysDictType>()
            .Where(dictType => demoDictTypes.Contains(dictType.DictType!))
            .ToListAsync(dictType => dictType.DictType!, cancellationToken);
        var demoFlag = await fsql.Select<SysConfig>()
            .Where(c => c.ConfigKey == InstallSeedData.DemoDataKey)
            .FirstAsync(c => c.ConfigValue, cancellationToken);

        // 缓存自检：热加载成功时用运行期连接做一次真实读写往返，否则退回按安装参数探测
        bool cacheOk;
        string cacheFailure;
        if (session is null)
        {
            var redis = await probeService.ProbeRedisAsync(spec.Redis, cancellationToken);
            cacheOk = redis.Success;
            cacheFailure = "缓存连接异常";
        }
        else
        {
            cacheOk = await session.ProbeCacheRoundTripAsync(cancellationToken);
            cacheFailure = "缓存读写异常（运行期连接）";
        }

        var existingMenuIds = await fsql.Select<SysMenu>()
            .Where(menu => expectedMenuIds.Contains(menu.MenuId))
            .ToListAsync(menu => menu.MenuId, cancellationToken);
        var existingDictTypes = await fsql.Select<SysDictType>()
            .Where(dictType => expectedDictTypes.Contains(dictType.DictType!))
            .ToListAsync(dictType => dictType.DictType!, cancellationToken);
        var existingConfigKeys = await fsql.Select<SysConfig>()
            .Where(config => expectedConfigKeys.Contains(config.ConfigKey!))
            .ToListAsync(config => config.ConfigKey!, cancellationToken);
        var grantedMenuIds = await fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == SystemConstants.SuperAdminRoleId)
            .ToListAsync(roleMenu => roleMenu.MenuId, cancellationToken);
        var registeredModules = await fsql.Select<SysModuleSeed>()
            .ToListAsync(seed => seed.ModuleName, cancellationToken);
        var existingPerms = await fsql.Select<SysMenu>()
            .Where(menu => expectedPerms.Contains(menu.Perms!))
            .ToListAsync(menu => menu.Perms!, cancellationToken);
        var existingDictData = (await fsql.Select<SysDictData>()
                .Where(dictData => expectedDictTypes.Contains(dictData.DictType!))
                .ToListAsync(cancellationToken))
            .Select(dictData => (Type: dictData.DictType ?? string.Empty, Value: dictData.DictValue ?? string.Empty))
            .ToHashSet();
        var selfScopeRoleExists = await fsql.Select<SysRole>()
            .Where(role => role.RoleId == InstallSeedData.SelfScopeRoleId)
            .AnyAsync(cancellationToken);
        var deptScopeRoleExists = await fsql.Select<SysRole>()
            .Where(role => role.RoleId == InstallSeedData.DeptScopeRoleId)
            .AnyAsync(cancellationToken);
        var selfScopeMenuIds = new List<long>();
        var deptScopeMenuIds = new List<long>();
        if (selfScopeRoleExists)
        {
            selfScopeMenuIds.AddRange(await fsql.Select<SysRoleMenu>()
                .Where(roleMenu => roleMenu.RoleId == InstallSeedData.SelfScopeRoleId)
                .ToListAsync(roleMenu => roleMenu.MenuId, cancellationToken));
        }

        if (deptScopeRoleExists)
        {
            deptScopeMenuIds.AddRange(await fsql.Select<SysRoleMenu>()
                .Where(roleMenu => roleMenu.RoleId == InstallSeedData.DeptScopeRoleId)
                .ToListAsync(roleMenu => roleMenu.MenuId, cancellationToken));
        }

        var problems = new List<string>();
        if (menuCount == 0)
        {
            problems.Add("菜单为空");
        }

        if (postCount == 0)
        {
            problems.Add("岗位为空");
        }

        if (string.IsNullOrWhiteSpace(adminUserName))
        {
            problems.Add("超级管理员不存在");
        }
        else if (!string.Equals(adminUserName, spec.Admin.UserName, StringComparison.Ordinal))
        {
            problems.Add($"超级管理员账号与本次安装配置不一致（期望 {spec.Admin.UserName}）");
        }

        if (!adminPostAssigned)
        {
            problems.Add("超级管理员默认岗位关联缺失");
        }

        if (clientIds.Except(existingClientIds).Any())
        {
            problems.Add("三端登录客户端初始化不完整");
        }

        var expectedDemoFlag = spec.DemoData ? "true" : "false";
        if (!string.Equals(demoFlag, expectedDemoFlag, StringComparison.Ordinal))
        {
            problems.Add($"演示数据标记与本次安装不一致（期望 {expectedDemoFlag}，实际 {demoFlag ?? "缺失"}）");
        }

        var demoViewerRoleExists = await fsql.Select<SysRole>()
            .Where(role => role.RoleId == InstallSeedData.DemoViewerRoleId)
            .AnyAsync(cancellationToken);
        if (spec.DemoData)
        {
            if (!selfScopeRoleExists || !deptScopeRoleExists || !demoViewerRoleExists)
            {
                problems.Add("演示角色初始化不完整");
            }

            var missingDemoUsers = demoUserIds.Except(existingDemoUserIds).ToList();
            if (missingDemoUsers.Count > 0)
            {
                problems.Add($"缺少 {missingDemoUsers.Count} 个演示账号");
            }

            if (demoViewerRoleExists)
            {
                // 红线：共享账号（含其全部启用角色）的授权必须严格是白名单子集
                var snapshot = await DemoAccountGrantInspector.InspectAsync(fsql, cancellationToken);
                if (snapshot.IsSuperAdmin)
                {
                    problems.Add("共享演示账号被授予超级管理员角色");
                }

                var whitelist = InstallSeedData.DemoViewerMenuPerms.ToHashSet(StringComparer.Ordinal);
                var extra = snapshot.GrantedPerms.Where(perms => !whitelist.Contains(perms)).Take(5).ToList();
                if (extra.Count > 0)
                {
                    problems.Add($"共享演示账号存在白名单外授权：{string.Join("、", extra)}");
                }
            }
        }
        else if (string.Equals(demoFlag, "true", StringComparison.Ordinal)
                 || existingDemoMenuIds.Count > 0
                 || existingDemoDictTypes.Count > 0
                 || existingDemoUserIds.Count > 0
                 || selfScopeRoleExists
                 || deptScopeRoleExists
                 || demoViewerRoleExists)
        {
            problems.Add("目标库残留演示数据，不能在未卸载演示数据时关闭演示开关");
        }

        if (!cacheOk)
        {
            problems.Add(cacheFailure);
        }

        var missingMenuModules = bundles
            .Select(bundle => (bundle.ModuleName,
                Count: bundle.Data.Menus.Count(menu => !existingMenuIds.Contains(menu.Id))))
            .Where(item => item.Count > 0)
            .Select(item => $"{item.ModuleName} {item.Count} 项")
            .ToList();
        if (missingMenuModules.Count > 0)
        {
            problems.Add($"缺失菜单：{string.Join("、", missingMenuModules)}");
        }

        var missingDictTypes = expectedDictTypes.Except(existingDictTypes).ToList();
        if (missingDictTypes.Count > 0)
        {
            problems.Add($"缺失字典类型 {missingDictTypes.Count} 个");
        }

        var missingConfigKeys = expectedConfigKeys.Except(existingConfigKeys).ToList();
        if (missingConfigKeys.Count > 0)
        {
            problems.Add($"缺失参数 {missingConfigKeys.Count} 个");
        }

        var missingDictData = expectedDictData.Except(existingDictData).ToList();
        if (missingDictData.Count > 0)
        {
            problems.Add($"缺失字典数据 {missingDictData.Count} 条");
        }

        var missingPerms = expectedPerms.Except(existingPerms, StringComparer.Ordinal).ToList();
        if (missingPerms.Count > 0)
        {
            problems.Add($"缺失关键权限点 {missingPerms.Count} 个（{string.Join("、", missingPerms.Take(5))}）");
        }

        var ungrantedMenuIds = expectedMenuIds.Except(grantedMenuIds).ToList();
        if (ungrantedMenuIds.Count > 0)
        {
            problems.Add($"超级管理员缺少 {ungrantedMenuIds.Count} 项菜单授权");
        }

        if (deptScopeRoleExists)
        {
            var ungrantedDeptScope = expectedMenuIds.Except(deptScopeMenuIds).ToList();
            if (ungrantedDeptScope.Count > 0)
            {
                problems.Add($"“本部门及以下”角色缺少 {ungrantedDeptScope.Count} 项菜单授权");
            }
        }

        if (selfScopeRoleExists)
        {
            var ungrantedSelfService = expectedSelfServiceMenuIds.Except(selfScopeMenuIds).ToList();
            if (ungrantedSelfService.Count > 0)
            {
                problems.Add($"“仅本人”角色缺少 {ungrantedSelfService.Count} 项自助菜单授权");
            }
        }

        var missingModules = bundles
            .Select(bundle => bundle.ModuleName)
            .Where(moduleName => !registeredModules.Any(item => string.Equals(item, moduleName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (missingModules.Count > 0)
        {
            problems.Add($"缺少模块种子登记：{string.Join("、", missingModules)}");
        }

        if (problems.Count > 0)
        {
            throw new InstallStepException("verify", "安装后自检未通过：" + string.Join("；", problems),
                "请重试安装；若仍失败，请下载安装日志并联系技术支持。");
        }

        // 按本次实际存在的演示角色生成文案，避免未写入演示角色时仍宣称"角色 1/3/4 授权完整"
        var demoRoleLabels = new List<string> { "1" };
        if (deptScopeRoleExists)
        {
            demoRoleLabels.Add("3");
        }

        if (selfScopeRoleExists)
        {
            demoRoleLabels.Add("4");
        }

        var roleSummary = demoRoleLabels.Count == 1
            ? "超级管理员授权完整（未写入演示角色）"
            : $"角色 {string.Join("/", demoRoleLabels)} 授权完整";
        return $"自检通过：菜单 {menuCount} 项（核心与模块种子齐全）、模块登记 {bundles.Count} 个、岗位 {postCount} 个、"
               + $"字典 {expectedDictTypes.Count} 类/{expectedDictData.Count} 条、参数 {expectedConfigKeys.Count} 个、"
               + $"权限点 {expectedPerms.Count} 个、{roleSummary}、"
               + (spec.DemoData ? "已写入演示数据、" : "未写入演示数据、")
               + "数据库与缓存连接正常";
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "运行期连接未切换，安装完成后需要重启服务")]
        public static partial void LogRestartNeeded(ILogger logger);
    }
}
