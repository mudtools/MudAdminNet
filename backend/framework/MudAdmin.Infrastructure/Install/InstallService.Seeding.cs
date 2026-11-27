using System.Globalization;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Infrastructure.Install;

public sealed partial class InstallService
{
    private static readonly JsonSerializerOptions ConfigJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    // ———————————————————— 基础数据 ————————————————————

    private async Task<string> SeedBaseDataAsync(InstallState state, IFreeSql fsql, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var createBy = SystemConstants.SuperAdminUserId;

        // 部门
        var deptIds = InstallSeedData.Depts.Select(d => d.Id).ToArray();
        var existingDepts = await fsql.Select<SysDept>().Where(d => deptIds.Contains(d.DeptId)).ToListAsync(d => d.DeptId, cancellationToken);
        var depts = InstallSeedData.Depts
            .Where(d => !existingDepts.Contains(d.Id))
            .Select(d => new SysDept
            {
                DeptId = d.Id,
                ParentId = d.ParentId,
                Ancestors = d.Ancestors,
                DeptName = d.Name,
                OrderNum = d.Order,
                Status = SystemConstants.Normal,
                DelFlag = "0",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ToList();
        if (depts.Count > 0)
        {
            await fsql.Insert(depts).ExecuteAffrowsAsync(cancellationToken);
        }

        // 岗位
        var postIds = InstallSeedData.Posts.Select(p => p.Id).ToArray();
        var existingPosts = await fsql.Select<SysPost>().Where(p => postIds.Contains(p.PostId)).ToListAsync(p => p.PostId, cancellationToken);
        var posts = InstallSeedData.Posts
            .Where(p => !existingPosts.Contains(p.Id))
            .Select(p => new SysPost
            {
                PostId = p.Id,
                DeptId = p.DeptId,
                PostCode = p.PostCode,
                PostName = p.PostName,
                PostSort = p.Sort,
                Status = SystemConstants.Normal,
                Remark = p.Remark,
                DelFlag = "0",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ToList();
        if (posts.Count > 0)
        {
            await fsql.Insert(posts).ExecuteAffrowsAsync(cancellationToken);
        }

        // 超级管理员角色
        if (!await fsql.Select<SysRole>().Where(r => r.RoleId == SystemConstants.SuperAdminRoleId).AnyAsync(cancellationToken))
        {
            await fsql.Insert(new SysRole
            {
                RoleId = SystemConstants.SuperAdminRoleId,
                RoleName = "超级管理员",
                RoleKey = SystemConstants.SuperAdminRoleKey,
                RoleSort = 1,
                DataScope = "1",
                MenuCheckStrictly = true,
                DeptCheckStrictly = true,
                Status = SystemConstants.Normal,
                Remark = "安装向导自动创建",
                DelFlag = "0",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ExecuteAffrowsAsync(cancellationToken);
        }

        // 数据权限演示角色（对照源端 sys_role 的 test1/test2）
        var roleIds = InstallSeedData.ExtraRoles.Select(r => r.Id).ToArray();
        var existingRoles = await fsql.Select<SysRole>().Where(r => roleIds.Contains(r.RoleId)).ToListAsync(r => r.RoleId, cancellationToken);
        var roles = InstallSeedData.ExtraRoles
            .Where(r => !existingRoles.Contains(r.Id))
            .Select(r => new SysRole
            {
                RoleId = r.Id,
                RoleName = r.Name,
                RoleKey = r.Key,
                RoleSort = r.Sort,
                DataScope = r.DataScope,
                MenuCheckStrictly = true,
                DeptCheckStrictly = true,
                Status = SystemConstants.Normal,
                Remark = r.Remark,
                DelFlag = "0",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ToList();
        if (roles.Count > 0)
        {
            await fsql.Insert(roles).ExecuteAffrowsAsync(cancellationToken);
        }

        // 声明式种子（菜单/字典/参数/授权）与模块自有表：
        // 与运行期“同步模块数据”共用同一实现；全新数据库不存在历史模块，关闭菜单停用治理。
        var seedResult = await _seedSynchronizer.SyncAsync(fsql,
            new ModuleSeedSyncOptions(Trigger: "install", DisableOrphanedMenus: false), cancellationToken);
        if (seedResult.Errors.Count > 0)
        {
            var detail = string.Join("；", seedResult.Errors);
            Log.LogError1(_logger, detail);
            throw new InstallStepException(InstallSteps.Seed, $"基础数据初始化失败：{detail}",
                "请重试安装；若仍失败，请下载安装日志并联系技术支持。");
        }

        foreach (var warning in seedResult.Warnings)
        {
            Log.LogWarning2(_logger, warning);
        }

        // 分模块结果写入状态文件，供安装报告 seedModules 明细展示
        state.SeedModules = seedResult.Modules
            .Select(module => new InstallSeedModuleState
            {
                ModuleName = module.ModuleName,
                SeedVersion = module.SeedVersion,
                Menus = module.Menus,
                DictTypes = module.DictTypes,
                DictData = module.DictData,
                Configs = module.Configs,
                Message = module.Message,
                Applied = module.Applied
            })
            .ToList();

        // 安装完成标记最后写入，避免半成品被识别为已安装
        var markerInserted = false;
        if (!await fsql.Select<SysConfig>().Where(c => c.ConfigKey == InstallSeedData.InstallTimeKey).AnyAsync(cancellationToken))
        {
            await fsql.Insert(new SysConfig
            {
                ConfigId = 1761700000000000005L,
                ConfigName = "安装完成时间",
                ConfigKey = InstallSeedData.InstallTimeKey,
                ConfigValue = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                ConfigType = SystemConstants.Yes,
                Remark = "系统安装完成后写入，用于识别数据库是否已完成安装",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ExecuteAffrowsAsync(cancellationToken);
            markerInserted = true;
        }

        // 三端登录客户端（管理端 / 业务端 / APP）
        var clientRowIds = InstallSeedData.Clients.Select(c => c.Id).ToArray();
        var existingClientRowIds = await fsql.Select<SysClient>()
            .Where(c => clientRowIds.Contains(c.Id))
            .ToListAsync(c => c.Id, cancellationToken);
        var clients = InstallSeedData.Clients
            .Where(client => !existingClientRowIds.Contains(client.Id))
            .Select(client => new SysClient
            {
                Id = client.Id,
                ClientId = client.ClientId,
                ClientKey = client.ClientKey,
                ClientSecret = Guid.NewGuid().ToString("N"),
                GrantType = client.GrantType,
                DeviceType = client.DeviceType,
                AccessPath = client.AccessPath,
                ActiveTimeout = client.ActiveTimeout,
                Timeout = client.Timeout,
                Status = SystemConstants.Normal,
                Domain = client.Domain,
                MinClientVersion = client.MinClientVersion,
                DelFlag = "0",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ToList();
        if (clients.Count > 0)
        {
            await fsql.Insert(clients).ExecuteAffrowsAsync(cancellationToken);
        }
        await BuiltInClientAccessPathSynchronizer.SyncAsync(fsql, cancellationToken);

        var moduleMessages = seedResult.Modules
            .Where(module => !string.IsNullOrWhiteSpace(module.Message))
            .Select(module => $"{module.ModuleName}：{module.Message}")
            .ToList();
        var summary = $"基础数据已初始化：部门 {depts.Count} 个、岗位 {posts.Count} 个、角色 {roles.Count} 个、"
                      + $"菜单 {seedResult.MenuInserted} 项（更新 {seedResult.MenuUpdated} 项）、"
                      + $"角色权限 {seedResult.RoleMenuInserted} 条、"
                      + $"字典类型 {seedResult.DictTypeInserted} 个、字典数据 {seedResult.DictDataInserted} 条、"
                      + $"参数 {seedResult.ConfigInserted + (markerInserted ? 1 : 0)} 个、登录客户端已就绪";
        return moduleMessages.Count == 0 ? summary : $"{summary}；{string.Join("；", moduleMessages)}";
    }

    // ———————————————————— 管理员 ————————————————————

    private static async Task<string> SeedAdminAsync(IFreeSql fsql, AdminSpec admin, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var exists = await fsql.Select<SysUser>().Where(u => u.UserId == SystemConstants.SuperAdminUserId).AnyAsync(cancellationToken);
        if (!exists)
        {
            var passwordHash = BCrypt.Net.BCrypt.HashPassword(admin.Password);
            await fsql.Insert(new SysUser
            {
                UserId = SystemConstants.SuperAdminUserId,
                DeptId = InstallSeedData.AdminDeptId,
                UserName = admin.UserName,
                NickName = admin.NickName,
                UserType = "sys_user",
                Email = admin.Email,
                PhoneNumber = string.Empty,
                Gender = "0",
                Password = passwordHash,
                Status = SystemConstants.Normal,
                Remark = "安装向导创建",
                DelFlag = "0",
                CreateDept = InstallSeedData.AdminDeptId,
                CreateBy = SystemConstants.SuperAdminUserId,
                CreateTime = now
            }).ExecuteAffrowsAsync(cancellationToken);
        }

        var roleAssigned = await fsql.Select<SysUserRole>()
            .Where(ur => ur.UserId == SystemConstants.SuperAdminUserId && ur.RoleId == SystemConstants.SuperAdminRoleId)
            .AnyAsync(cancellationToken);
        if (!roleAssigned)
        {
            await fsql.Insert(new SysUserRole
            {
                UserId = SystemConstants.SuperAdminUserId,
                RoleId = SystemConstants.SuperAdminRoleId
            }).ExecuteAffrowsAsync(cancellationToken);
        }

        // 管理员默认岗位：用户管理列表/导出依赖该关联，缺失时岗位列为空
        var postAssigned = await fsql.Select<SysUserPost>()
            .Where(up => up.UserId == SystemConstants.SuperAdminUserId
                         && up.PostId == InstallSeedData.DefaultPostId)
            .AnyAsync(cancellationToken);
        if (!postAssigned)
        {
            await fsql.Insert(new SysUserPost
            {
                UserId = SystemConstants.SuperAdminUserId,
                PostId = InstallSeedData.DefaultPostId
            }).ExecuteAffrowsAsync(cancellationToken);
        }

        // 数据权限演示账号（对照源端 sys_user 的 test/test1），已存在则保留原密码
        var demoCreated = 0;
        foreach (var demo in InstallSeedData.DemoUsers)
        {
            var userExists = await fsql.Select<SysUser>().Where(u => u.UserId == demo.Id).AnyAsync(cancellationToken);
            if (!userExists)
            {
                await fsql.Insert(new SysUser
                {
                    UserId = demo.Id,
                    DeptId = demo.DeptId,
                    UserName = demo.UserName,
                    NickName = demo.NickName,
                    UserType = "sys_user",
                    Email = string.Empty,
                    PhoneNumber = string.Empty,
                    Gender = "0",
                    Password = BCrypt.Net.BCrypt.HashPassword(demo.Password),
                    Status = SystemConstants.Normal,
                    Remark = "安装向导演示账号，请及时修改密码",
                    DelFlag = "0",
                    CreateDept = InstallSeedData.AdminDeptId,
                    CreateBy = SystemConstants.SuperAdminUserId,
                    CreateTime = now
                }).ExecuteAffrowsAsync(cancellationToken);
                demoCreated++;
            }

            var demoRoleAssigned = await fsql.Select<SysUserRole>()
                .Where(ur => ur.UserId == demo.Id && ur.RoleId == demo.RoleId)
                .AnyAsync(cancellationToken);
            if (!demoRoleAssigned)
            {
                await fsql.Insert(new SysUserRole { UserId = demo.Id, RoleId = demo.RoleId })
                    .ExecuteAffrowsAsync(cancellationToken);
            }
        }

        var adminMessage = exists
            ? $"超级管理员 {admin.UserName} 已存在，保留原账号"
            : $"超级管理员 {admin.UserName} 已创建";
        return demoCreated > 0
            ? $"{adminMessage}；已创建 {demoCreated} 个演示账号（test/test1，初始密码 {InstallSeedData.DemoUserPassword}）"
            : adminMessage;
    }

    // ———————————————————— 配置写入 ————————————————————

    /// <summary>
    /// 增量写入部署配置：只覆盖 FreeSql / Redis 两节，保留运维手工添加的其它键（合并逻辑见
    /// <see cref="InstallConfigWriter"/>）。现有文件无法解析时拒绝写入并保留原文件。
    /// </summary>
    private async Task WriteConfigFileAsync(InstallSpec spec, CancellationToken cancellationToken)
    {
        var path = _options.ConfigFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var overrides = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["freeSql"] = new Dictionary<string, object?>
            {
                ["provider"] = spec.Database.Provider,
                ["connectionString"] = BuildDatabaseConnectionString(spec.Database, includeDatabase: true),
                ["slaveConnectionString"] = null,
                // 显式写入开关，避免"只填从库串却忘了开开关"导致读写分离静默不生效（自检也会告警）
                ["slaveEnabled"] = false,
                ["autoSyncStructure"] = true
            },
            ["redis"] = new Dictionary<string, object?>
            {
                ["configuration"] = BuildRedisConfiguration(spec.Redis),
                ["database"] = spec.Redis.Database
            }
        };

        var existing = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
        var content = InstallConfigWriter.Merge(existing, overrides);

        // 原子替换：先写临时文件再 Move，避免写入中断留下半个配置文件
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, content, Encoding.UTF8, cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    internal static string BuildRedisConfiguration(RedisSpec redis)
    {
        var builder = new StringBuilder();
        builder.Append(redis.Host).Append(':').Append(redis.Port);
        if (!string.IsNullOrEmpty(redis.Password))
        {
            builder.Append(",password=");
            var password = redis.Password;
            builder.Append(password.IndexOfAny([',', ' ', '"']) >= 0 ? $"\"{password.Replace("\"", "\\\"")}\"" : password);
        }
        // 库号只经 Redis:Database 表达（安装写入同批的 "database" 键），连接串不再重复 defaultDatabase
        builder.Append(",abortConnect=false");
        return builder.ToString();
    }

    // ———————————————————— 自检与报告 ————————————————————

    /// <summary>
    /// 安装后自检：数据完整性用<b>运行期容器</b>里的 IFreeSql 校验（证明"装完就能用的那套连接"真的可用），
    /// 而不是安装期的临时实例。热加载未生效时退回安装期实例，并在结果里如实标注需重启。
    /// </summary>
    private async Task<string> VerifyInstallAsync(InstallSpec spec, bool runtimeWired, CancellationToken cancellationToken)
    {
        using var scope = runtimeWired ? _scopeFactory.CreateScope() : null;
        using var installSql = runtimeWired ? null : BuildInstallSql(spec.Database);
        IFreeSql fsql;
        if (scope is null)
        {
            fsql = installSql!;
        }
        else
        {
            try
            {
                // 首次解析会真正建连（AutoSyncStructure 生效），失败即"装完也用不了"，按自检失败上报
                fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InstallStepException("verify", "安装后自检未通过：运行期数据库连接不可用",
                    "请确认数据库连接配置正确后重试；若配置无误，请下载安装日志并联系技术支持。", ex);
            }
        }

        var detail = await VerifyDataAsync(fsql, spec, scope?.ServiceProvider, cancellationToken);
        return runtimeWired ? $"{detail}；运行期容器自检通过" : $"{detail}；运行期连接未切换，需重启服务后生效";
    }

    private async Task<string> VerifyDataAsync(IFreeSql fsql, InstallSpec spec, IServiceProvider? runtimeServices,
        CancellationToken cancellationToken)
    {
        var bundles = _seedSynchronizer.BuildBundles();
        var expectedMenuIds = bundles.SelectMany(bundle => bundle.Data.Menus).Select(menu => menu.Id).Distinct().ToList();
        var expectedDictTypes = bundles.SelectMany(bundle => bundle.Data.DictTypes).Select(dictType => dictType.Type).Distinct().ToList();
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
        var adminExists = await fsql.Select<SysUser>().Where(u => u.UserId == SystemConstants.SuperAdminUserId).AnyAsync(cancellationToken);
        var marker = await fsql.Select<SysConfig>().Where(c => c.ConfigKey == InstallSeedData.InstallTimeKey).AnyAsync(cancellationToken);

        // 缓存自检：热加载成功时用运行期连接做一次真实读写往返（证明"装完即可用"），
        // 否则退回按安装参数探测（此时运行期连接还指向旧配置/空配置）
        bool cacheOk;
        string cacheFailure;
        if (runtimeServices is null)
        {
            var redis = await ProbeRedisAsync(spec.Redis, cancellationToken);
            cacheOk = redis.Success;
            cacheFailure = "缓存连接异常";
        }
        else
        {
            cacheOk = await ProbeCacheRoundTripAsync(runtimeServices, cancellationToken);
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
        var selfScopeMenuIds = new List<long>();
        if (selfScopeRoleExists)
        {
            selfScopeMenuIds.AddRange(await fsql.Select<SysRoleMenu>()
                .Where(roleMenu => roleMenu.RoleId == InstallSeedData.SelfScopeRoleId)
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
        if (!adminExists)
        {
            problems.Add("超级管理员不存在");
        }
        if (!marker)
        {
            problems.Add("缺少安装完成标记");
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
            .Where(moduleName => !registeredModules.Contains(moduleName, StringComparer.OrdinalIgnoreCase))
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

        return $"自检通过：菜单 {menuCount} 项（核心与模块种子齐全）、模块登记 {bundles.Count} 个、岗位 {postCount} 个、"
               + $"字典 {expectedDictTypes.Count} 类/{expectedDictData.Count} 条、参数 {expectedConfigKeys.Count} 个、"
               + $"权限点 {expectedPerms.Count} 个、角色 1/3/4 授权完整、数据库与缓存连接正常";
    }

    /// <summary>缓存读写往返自检（走运行期 ICacheStore，即与业务完全相同的连接与序列化路径）。</summary>
    private static async Task<bool> ProbeCacheRoundTripAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            var cache = services.GetRequiredService<ICacheStore>();
            var key = $"install:verify:{Guid.NewGuid():N}";
            await cache.SetAsync(key, "ok", TimeSpan.FromMinutes(1), cancellationToken);
            var value = await cache.GetAsync<string>(key, cancellationToken);
            await cache.RemoveAsync(key, cancellationToken);
            return value == "ok";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private async Task WriteReportAsync(InstallState state, CancellationToken cancellationToken)
    {
        var report = BuildReport(state);
        var path = _options.ReportFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, ReportJsonOptions), Encoding.UTF8, cancellationToken);
    }

    private object BuildReport(InstallState? state)
    {
        var config = state?.LastConfig;
        return new
        {
            product = "MudAdmin",
            version = state?.Version ?? _options.Version,
            seedVersion = InstallSeedData.SeedVersion,
            generatedAt = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            status = state?.Status ?? InstallStatuses.NotInstalled,
            mode = Mode,
            configWritable = IsConfigWritable,
            startedAt = state?.StartedAt?.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            completedAt = state?.CompletedAt?.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            adminUserName = state?.AdminUserName,
            requiresRestart = state?.RequiresRestart ?? false,
            seedModules = state?.SeedModules.Select(module => new
            {
                moduleName = module.ModuleName,
                seedVersion = module.SeedVersion,
                menus = module.Menus,
                dictTypes = module.DictTypes,
                dictData = module.DictData,
                configs = module.Configs,
                message = module.Message,
                applied = module.Applied
            }),
            steps = state?.Steps.Select(s => new
            {
                key = s.Key,
                name = s.Name,
                status = s.Status,
                message = s.Message,
                elapsedMs = s.ElapsedMs
            }),
            database = config is null
                ? null
                : new
                {
                    provider = config.DatabaseProvider ?? "mysql",
                    host = config.DatabaseHost,
                    port = config.DatabasePort,
                    name = config.DatabaseName,
                    userName = config.DatabaseUserName
                },
            redis = config is null
                ? null
                : new
                {
                    host = config.RedisHost,
                    port = config.RedisPort,
                    database = config.RedisDatabase
                }
        };
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "安装种子落库失败：{Errors}")]
        public static partial void LogError1(ILogger logger, string errors);

        [LoggerMessage(Level = LogLevel.Warning, Message = "安装种子告警：{Warning}")]
        public static partial void LogWarning2(ILogger logger, string warning);

    }
}
