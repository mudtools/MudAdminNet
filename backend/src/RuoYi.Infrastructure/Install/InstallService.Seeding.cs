using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Infrastructure.Install;

public sealed partial class InstallService
{
    private static readonly JsonSerializerOptions ConfigJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    // ———————————————————— 基础数据 ————————————————————

    /// <summary>模块是否启用：按 <c>RuoYi.Modules.{ModuleName}</c> 程序集名精确匹配，避免相近名称误判。</summary>
    private bool IsModuleEnabled(string moduleName)
    {
        var expected = $"RuoYi.Modules.{moduleName}";
        return _options.ModuleAssemblies.Any(a =>
            string.Equals(a.GetName().Name, expected, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>收集核心与已启用模块声明的种子数据（顺序由 contributor 的 Order 决定）。</summary>
    private IReadOnlyList<SeedBundle> BuildSeedBundles()
    {
        var bundles = new List<SeedBundle>
        {
            new("Core", new ModuleSeedData(InstallSeedData.Menus, InstallSeedData.DictTypes,
                InstallSeedData.DictData, InstallSeedData.Configs, Array.Empty<long>()))
        };
        bundles.AddRange(_seedContributors
            .Where(contributor => IsModuleEnabled(contributor.ModuleName))
            .Select(contributor => new SeedBundle(contributor.ModuleName, contributor.GetSeedData())));
        return bundles;
    }

    private async Task<string> SeedBaseDataAsync(IFreeSql fsql, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var createBy = SystemConstants.SUPER_ADMIN_USER_ID;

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
                Status = SystemConstants.NORMAL,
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
                Status = SystemConstants.NORMAL,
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
        if (!await fsql.Select<SysRole>().Where(r => r.RoleId == SystemConstants.SUPER_ADMIN_ROLE_ID).AnyAsync(cancellationToken))
        {
            await fsql.Insert(new SysRole
            {
                RoleId = SystemConstants.SUPER_ADMIN_ROLE_ID,
                RoleName = "超级管理员",
                RoleKey = SystemConstants.SUPER_ADMIN_ROLE_KEY,
                RoleSort = 1,
                DataScope = "1",
                MenuCheckStrictly = true,
                DeptCheckStrictly = true,
                Status = SystemConstants.NORMAL,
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
                Status = SystemConstants.NORMAL,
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

        // 菜单（目录 / 菜单 / 按钮）：先收集核心与模块声明并校验，再统一落库
        var bundles = BuildSeedBundles();
        var validation = InstallSeedValidator.Validate(bundles);
        foreach (var warning in validation.Warnings)
        {
            _logger.LogWarning("安装种子校验告警：{Warning}", warning);
        }
        if (validation.Errors.Count > 0)
        {
            var detail = string.Join("；", validation.Errors);
            _logger.LogError("安装种子校验失败：{Errors}", detail);
            throw new InstallStepException(InstallSteps.Seed, $"种子数据校验失败：{detail}",
                "请更新到最新安装包；若仍失败，请联系技术支持。");
        }

        var menuSeeds = bundles.SelectMany(bundle => bundle.Data.Menus).ToList();
        var menuIds = menuSeeds.Select(m => m.Id).ToArray();
        var existingMenus = await fsql.Select<SysMenu>().Where(m => menuIds.Contains(m.MenuId)).ToListAsync(m => m.MenuId, cancellationToken);
        var menus = menuSeeds
            .Where(m => !existingMenus.Contains(m.Id))
            .Select(m => new SysMenu
            {
                MenuId = m.Id,
                ParentId = m.ParentId,
                MenuName = m.Name,
                OrderNum = m.Order,
                MenuType = m.Type,
                Path = m.Path ?? string.Empty,
                Component = m.Component,
                IsFrame = SystemConstants.NO,
                IsCache = SystemConstants.NO,
                Visible = m.Hidden ? "1" : "0",
                Status = SystemConstants.NORMAL,
                Perms = m.Perms,
                Icon = m.Icon ?? "#",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ToList();
        if (menus.Count > 0)
        {
            await fsql.Insert(menus).ExecuteAffrowsAsync(cancellationToken);
        }

        // 角色菜单授权（默认权限数据）：
        // · 超级管理员 / 本部门及以下：关联全部菜单（数据差异由 data_scope 控制，与源端一致）；
        // · 仅本人：授予核心与已启用模块声明的自助菜单范围，保证演示账号登录后可见可办。
        var allMenuIds = menuSeeds.Select(m => m.Id).ToList();
        var selfServiceMenuIds = bundles
            .SelectMany(bundle => bundle.Data.SelfServiceMenuIds)
            .Where(menuIds.Contains)
            .Distinct()
            .ToList();
        var grants = new Dictionary<long, IReadOnlyCollection<long>>
        {
            [SystemConstants.SUPER_ADMIN_ROLE_ID] = allMenuIds,
            [InstallSeedData.DeptScopeRoleId] = allMenuIds,
            [InstallSeedData.SelfScopeRoleId] = selfServiceMenuIds
        };

        var roleMenus = new List<SysRoleMenu>();
        foreach (var (roleId, grantMenuIds) in grants)
        {
            var existingRoleMenus = await fsql.Select<SysRoleMenu>()
                .Where(rm => rm.RoleId == roleId)
                .ToListAsync(rm => rm.MenuId, cancellationToken);
            var granted = new HashSet<long>(existingRoleMenus);
            roleMenus.AddRange(grantMenuIds
                .Where(granted.Add)
                .Select(id => new SysRoleMenu { RoleId = roleId, MenuId = id }));
        }
        if (roleMenus.Count > 0)
        {
            await fsql.Insert(roleMenus).ExecuteAffrowsAsync(cancellationToken);
        }

        // 字典类型
        var dictTypeSeeds = bundles.SelectMany(bundle => bundle.Data.DictTypes).ToList();
        var dictTypeIds = dictTypeSeeds.Select(d => d.Id).ToArray();
        var existingDictTypes = await fsql.Select<SysDictType>().Where(d => dictTypeIds.Contains(d.DictId)).ToListAsync(d => d.DictId, cancellationToken);
        var dictTypes = dictTypeSeeds
            .Where(d => !existingDictTypes.Contains(d.Id))
            .Select(d => new SysDictType
            {
                DictId = d.Id,
                DictName = d.Name,
                DictType = d.Type,
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ToList();
        if (dictTypes.Count > 0)
        {
            await fsql.Insert(dictTypes).ExecuteAffrowsAsync(cancellationToken);
        }

        // 字典数据
        var dictDataSeeds = bundles.SelectMany(bundle => bundle.Data.DictData).ToList();
        var dictDataIds = dictDataSeeds.Select(d => d.Id).ToArray();
        var existingDictData = await fsql.Select<SysDictData>().Where(d => dictDataIds.Contains(d.DictCode)).ToListAsync(d => d.DictCode, cancellationToken);
        var dictData = dictDataSeeds
            .Where(d => !existingDictData.Contains(d.Id))
            .Select(d => new SysDictData
            {
                DictCode = d.Id,
                DictSort = d.Sort,
                DictLabel = d.Label,
                DictValue = d.Value,
                DictType = d.Type,
                ListClass = d.ListClass,
                CssClass = d.CssClass,
                IsDefault = d.Default ? SystemConstants.YES : SystemConstants.NO,
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ToList();
        if (dictData.Count > 0)
        {
            await fsql.Insert(dictData).ExecuteAffrowsAsync(cancellationToken);
        }

        // 系统参数（安装完成标记最后写入，避免半成品被识别为已安装）
        var configSeeds = bundles.SelectMany(bundle => bundle.Data.Configs).ToList();
        var configIds = configSeeds.Select(c => c.Id).ToArray();
        var existingConfigs = await fsql.Select<SysConfig>().Where(c => configIds.Contains(c.ConfigId)).ToListAsync(c => c.ConfigId, cancellationToken);
        var configs = configSeeds
            .Where(c => !existingConfigs.Contains(c.Id))
            .Select(c => new SysConfig
            {
                ConfigId = c.Id,
                ConfigName = c.Name,
                ConfigKey = c.Key,
                ConfigValue = c.Value,
                ConfigType = c.Type,
                Remark = c.Remark,
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ToList();

        if (!configs.Any(c => c.ConfigKey == InstallSeedData.InstallTimeKey)
            && !await fsql.Select<SysConfig>().Where(c => c.ConfigKey == InstallSeedData.InstallTimeKey).AnyAsync(cancellationToken))
        {
            configs.Add(new SysConfig
            {
                ConfigId = 1761700000000000005L,
                ConfigName = "安装完成时间",
                ConfigKey = InstallSeedData.InstallTimeKey,
                ConfigValue = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"),
                ConfigType = SystemConstants.YES,
                Remark = "系统安装完成后写入，用于识别数据库是否已完成安装",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            });
        }

        if (configs.Count > 0)
        {
            await fsql.Insert(configs).ExecuteAffrowsAsync(cancellationToken);
        }

        // 默认登录客户端
        var clientId = _configuration["Auth:DefaultClientId"] ?? InstallSeedData.DefaultClientId;
        if (!await fsql.Select<SysClient>().Where(c => c.Id == InstallSeedData.DefaultClientRowId).AnyAsync(cancellationToken))
        {
            await fsql.Insert(new SysClient
            {
                Id = InstallSeedData.DefaultClientRowId,
                ClientId = clientId,
                ClientKey = "pc",
                ClientSecret = Guid.NewGuid().ToString("N"),
                GrantType = "password,sms,email,social",
                DeviceType = "pc",
                AccessPath = SysClient.ACCESS_PATH_ALL,
                ActiveTimeout = 1800,
                Timeout = 604800,
                Status = SystemConstants.NORMAL,
                DelFlag = "0",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = createBy,
                CreateTime = now
            }).ExecuteAffrowsAsync(cancellationToken);
        }

        // 模块种子（工作流分类/表达式/示例流程等）：核心安装包不直接依赖模块程序集
        var moduleMessages = new List<string>();
        foreach (var contributor in _seedContributors)
        {
            if (!IsModuleEnabled(contributor.ModuleName))
            {
                continue;
            }

            try
            {
                var message = await contributor.SeedAsync(fsql, cancellationToken);
                if (!string.IsNullOrWhiteSpace(message))
                {
                    moduleMessages.Add($"{contributor.ModuleName}：{message}");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "模块 {Module} 安装种子初始化失败", contributor.ModuleName);
                throw new InstallStepException(InstallSteps.Seed, "模块基础数据初始化失败",
                    "请重试安装；若仍失败，请下载安装日志并联系技术支持。");
            }
        }

        var summary = $"基础数据已初始化：部门 {depts.Count} 个、岗位 {posts.Count} 个、角色 {roles.Count} 个、菜单 {menus.Count} 项、"
                      + $"角色权限 {roleMenus.Count} 条、字典类型 {dictTypes.Count} 个、字典数据 {dictData.Count} 条、"
                      + $"参数 {configs.Count} 个、登录客户端已就绪";
        return moduleMessages.Count == 0 ? summary : $"{summary}；{string.Join("；", moduleMessages)}";
    }

    // ———————————————————— 管理员 ————————————————————

    private async Task<string> SeedAdminAsync(IFreeSql fsql, AdminSpec admin, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var exists = await fsql.Select<SysUser>().Where(u => u.UserId == SystemConstants.SUPER_ADMIN_USER_ID).AnyAsync(cancellationToken);
        if (!exists)
        {
            var passwordHash = BCrypt.Net.BCrypt.HashPassword(admin.Password);
            await fsql.Insert(new SysUser
            {
                UserId = SystemConstants.SUPER_ADMIN_USER_ID,
                DeptId = InstallSeedData.AdminDeptId,
                UserName = admin.UserName,
                NickName = admin.NickName,
                UserType = "sys_user",
                Email = admin.Email,
                PhoneNumber = string.Empty,
                Gender = "0",
                Password = passwordHash,
                Status = SystemConstants.NORMAL,
                Remark = "安装向导创建",
                DelFlag = "0",
                CreateDept = InstallSeedData.AdminDeptId,
                CreateBy = SystemConstants.SUPER_ADMIN_USER_ID,
                CreateTime = now
            }).ExecuteAffrowsAsync(cancellationToken);
        }

        var roleAssigned = await fsql.Select<SysUserRole>()
            .Where(ur => ur.UserId == SystemConstants.SUPER_ADMIN_USER_ID && ur.RoleId == SystemConstants.SUPER_ADMIN_ROLE_ID)
            .AnyAsync(cancellationToken);
        if (!roleAssigned)
        {
            await fsql.Insert(new SysUserRole
            {
                UserId = SystemConstants.SUPER_ADMIN_USER_ID,
                RoleId = SystemConstants.SUPER_ADMIN_ROLE_ID
            }).ExecuteAffrowsAsync(cancellationToken);
        }

        // 管理员默认岗位：用户管理列表/导出依赖该关联，缺失时岗位列为空
        var postAssigned = await fsql.Select<SysUserPost>()
            .Where(up => up.UserId == SystemConstants.SUPER_ADMIN_USER_ID
                         && up.PostId == InstallSeedData.DefaultPostId)
            .AnyAsync(cancellationToken);
        if (!postAssigned)
        {
            await fsql.Insert(new SysUserPost
            {
                UserId = SystemConstants.SUPER_ADMIN_USER_ID,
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
                    Status = SystemConstants.NORMAL,
                    Remark = "安装向导演示账号，请及时修改密码",
                    DelFlag = "0",
                    CreateDept = InstallSeedData.AdminDeptId,
                    CreateBy = SystemConstants.SUPER_ADMIN_USER_ID,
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

    private async Task WriteConfigFileAsync(InstallSpec spec, CancellationToken cancellationToken)
    {
        var payload = new
        {
            FreeSql = new
            {
                Provider = spec.Database.Provider,
                ConnectionString = BuildDatabaseConnectionString(spec.Database, includeDatabase: true),
                SlaveConnectionString = (string?)null,
                AutoSyncStructure = true
            },
            Redis = new
            {
                Configuration = BuildRedisConfiguration(spec.Redis),
                Database = spec.Redis.Database
            }
        };

        var path = _options.ConfigFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(payload, ConfigJsonOptions), Encoding.UTF8, cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    private static string BuildRedisConfiguration(RedisSpec redis)
    {
        var builder = new StringBuilder();
        builder.Append(redis.Host).Append(':').Append(redis.Port);
        if (!string.IsNullOrEmpty(redis.Password))
        {
            builder.Append(",password=");
            var password = redis.Password;
            builder.Append(password.IndexOfAny([',', ' ', '"']) >= 0 ? $"\"{password.Replace("\"", "\\\"")}\"" : password);
        }
        builder.Append(",defaultDatabase=").Append(redis.Database);
        builder.Append(",abortConnect=false");
        return builder.ToString();
    }

    // ———————————————————— 自检与报告 ————————————————————

    private async Task<string> VerifyInstallAsync(InstallSpec spec, CancellationToken cancellationToken)
    {
        using var fsql = BuildInstallSql(spec.Database);
        var bundles = BuildSeedBundles();
        var expectedMenuIds = bundles.SelectMany(bundle => bundle.Data.Menus).Select(menu => menu.Id).Distinct().ToList();
        var expectedDictTypes = bundles.SelectMany(bundle => bundle.Data.DictTypes).Select(dictType => dictType.Type).Distinct().ToList();
        var expectedConfigKeys = bundles.SelectMany(bundle => bundle.Data.Configs).Select(config => config.Key).Distinct().ToList();

        var menuCount = await fsql.Select<SysMenu>().CountAsync(cancellationToken);
        var postCount = await fsql.Select<SysPost>().CountAsync(cancellationToken);
        var adminExists = await fsql.Select<SysUser>().Where(u => u.UserId == SystemConstants.SUPER_ADMIN_USER_ID).AnyAsync(cancellationToken);
        var marker = await fsql.Select<SysConfig>().Where(c => c.ConfigKey == InstallSeedData.InstallTimeKey).AnyAsync(cancellationToken);
        var redis = await ProbeRedisAsync(spec.Redis, cancellationToken);

        var existingMenuIds = await fsql.Select<SysMenu>()
            .Where(menu => expectedMenuIds.Contains(menu.MenuId))
            .ToListAsync(menu => menu.MenuId, cancellationToken);
        var existingDictTypes = await fsql.Select<SysDictType>()
            .Where(dictType => expectedDictTypes.Contains(dictType.DictType))
            .ToListAsync(dictType => dictType.DictType, cancellationToken);
        var existingConfigKeys = await fsql.Select<SysConfig>()
            .Where(config => expectedConfigKeys.Contains(config.ConfigKey))
            .ToListAsync(config => config.ConfigKey, cancellationToken);
        var grantedMenuIds = await fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == SystemConstants.SUPER_ADMIN_ROLE_ID)
            .ToListAsync(roleMenu => roleMenu.MenuId, cancellationToken);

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
        if (!redis.Success)
        {
            problems.Add("缓存连接异常");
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

        var ungrantedMenuIds = expectedMenuIds.Except(grantedMenuIds).ToList();
        if (ungrantedMenuIds.Count > 0)
        {
            problems.Add($"超级管理员缺少 {ungrantedMenuIds.Count} 项菜单授权");
        }

        if (problems.Count > 0)
        {
            throw new InstallStepException("verify", "安装后自检未通过：" + string.Join("；", problems),
                "请重试安装；若仍失败，请下载安装日志并联系技术支持。");
        }

        return $"自检通过：菜单 {menuCount} 项（核心与模块种子齐全）、岗位 {postCount} 个、"
               + $"字典 {expectedDictTypes.Count} 类、参数 {expectedConfigKeys.Count} 个、管理员授权完整、数据库与缓存连接正常";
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
            product = "RuoYi.Net",
            version = state?.Version ?? _options.Version,
            seedVersion = InstallSeedData.SeedVersion,
            generatedAt = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            status = state?.Status ?? InstallStatuses.NotInstalled,
            mode = Mode,
            configWritable = IsConfigWritable,
            startedAt = state?.StartedAt?.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            completedAt = state?.CompletedAt?.ToString("yyyy-MM-dd HH:mm:ss zzz"),
            adminUserName = state?.AdminUserName,
            requiresRestart = state?.RequiresRestart ?? false,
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
}
