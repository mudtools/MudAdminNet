using System.Globalization;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Install;

public sealed partial class InstallService
{
    private static readonly JsonSerializerOptions ConfigJsonOptions = JsonDefaults.LocalFile;

    // 基础数据

    private async Task<string> SeedBaseDataAsync(InstallState state, IFreeSql fsql, bool demoData,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var createBy = SystemConstants.SuperAdminUserId;

        // 部门（只装结构骨架；演示部门由 DemoDataSeeder 负责）
        var deptSeeds = InstallSeedData.Depts.Where(d => !d.Demo).ToList();
        var deptIds = deptSeeds.Select(d => d.Id).ToArray();
        var existingDepts = await fsql.Select<SysDept>().Where(d => deptIds.Contains(d.DeptId)).ToListAsync(d => d.DeptId, cancellationToken);
        var depts = deptSeeds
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

        // 岗位（只装管理员使用的默认岗位；其余为演示数据）
        var postSeeds = InstallSeedData.Posts.Where(p => !p.Demo).ToList();
        var postIds = postSeeds.Select(p => p.Id).ToArray();
        var existingPosts = await fsql.Select<SysPost>().Where(p => postIds.Contains(p.PostId)).ToListAsync(p => p.PostId, cancellationToken);
        var posts = postSeeds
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

        // 数据权限演示角色（本部门及以下 / 仅本人）属于演示数据，由 DemoDataSeeder 在下方统一写入

        // 演示组织数据（部门/岗位/角色/示例单据规则）：必须在模块种子同步之前写入，角色存在后才能拿到菜单授权
        DemoDataSeeder.DemoOrganizationResult? demoOrganization = null;
        if (demoData)
        {
            demoOrganization = await _demoSeeder.SeedOrganizationAsync(fsql, cancellationToken);
        }

        // 声明式种子（菜单/字典/参数/授权）与模块自有表：
        // 与运行期“同步模块数据”共用同一实现；全新数据库不存在历史模块，关闭菜单停用治理。
        // 演示数据只在本次勾选时落库（RunDemoData），运行期自动补种不会补演示内容。
        var seedResult = await _seedSynchronizer.SyncAsync(fsql,
            new ModuleSeedSyncOptions(Trigger: "install", DisableOrphanedMenus: false, RunDemoData: demoData),
            cancellationToken);
        if (seedResult.Errors.Count > 0)
        {
            var detail = string.Join("；", seedResult.Errors);
            Log.LogSeedFailed(_logger, detail);
            throw new InstallStepException(InstallSteps.Seed, $"基础数据初始化失败：{detail}",
                "请重试安装；若仍失败，请下载安装日志并联系技术支持。");
        }

        foreach (var warning in seedResult.Warnings)
        {
            Log.LogSeedWarning(_logger, warning);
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
        var summary = $"基础数据已初始化：部门 {depts.Count} 个、岗位 {posts.Count} 个、"
                      + $"菜单 {seedResult.MenuInserted} 项（更新 {seedResult.MenuUpdated} 项）、"
                      + $"角色权限 {seedResult.RoleMenuInserted} 条、"
                      + $"字典类型 {seedResult.DictTypeInserted} 个、字典数据 {seedResult.DictDataInserted} 条、"
                      + $"参数 {seedResult.ConfigInserted} 个、登录客户端已就绪";
        if (demoOrganization is not null)
        {
            summary += $"；演示数据：部门 {demoOrganization.Depts} 个、岗位 {demoOrganization.Posts} 个、"
                       + $"角色 {demoOrganization.Roles} 个、示例单据规则 {demoOrganization.BillRules} 条";
        }

        return moduleMessages.Count == 0 ? summary : $"{summary}；{string.Join("；", moduleMessages)}";
    }

    // 管理员

    private async Task<string> SeedAdminAsync(IFreeSql fsql, AdminSpec admin, bool demoData,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var passwordHash = _passwordVerifier.Hash(admin.Password);
        var adminUser = await fsql.Select<SysUser>()
            .Where(user => user.UserId == SystemConstants.SuperAdminUserId)
            .FirstAsync(cancellationToken);
        if (adminUser is null)
        {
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
        else
        {
            adminUser.UserName = admin.UserName;
            adminUser.NickName = admin.NickName;
            adminUser.Email = admin.Email;
            adminUser.Password = passwordHash;
            adminUser.Status = SystemConstants.Normal;
            adminUser.DelFlag = "0";
            adminUser.UpdateBy = SystemConstants.SuperAdminUserId;
            adminUser.UpdateTime = now;
            await fsql.Update<SysUser>()
                .Set(user => user.UserName, adminUser.UserName)
                .Set(user => user.NickName, adminUser.NickName)
                .Set(user => user.Email, adminUser.Email)
                .Set(user => user.Password, adminUser.Password)
                .Set(user => user.Status, adminUser.Status)
                .Set(user => user.DelFlag, adminUser.DelFlag)
                .Set(user => user.UpdateBy, adminUser.UpdateBy)
                .Set(user => user.UpdateTime, adminUser.UpdateTime)
                .Where(user => user.UserId == adminUser.UserId)
                .ExecuteAffrowsAsync(cancellationToken);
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

        // 演示账号（test/test1/共享账号）与"演示数据已写入"标记：只在本次勾选演示时创建，关闭时明确写入 false
        var demoUsers = demoData
            ? await _demoSeeder.SeedUsersAsync(fsql, cancellationToken)
            : new DemoDataSeeder.DemoUserSeedResult(0, []);
        if (demoUsers.Credentials.Count > 0)
        {
            // 共享账号创建后补白名单授权；角色与菜单已在前面的组织/同步步骤落库
            await DemoDataSeeder.SeedDemoViewerGrantsAsync(fsql, cancellationToken);
        }
        await DemoDataSeeder.MarkAppliedAsync(fsql, demoData, cancellationToken);

        var adminMessage = adminUser is null
            ? $"超级管理员 {admin.UserName} 已创建"
            : $"超级管理员 {admin.UserName} 已按本次安装配置更新";
        var demoMessage = demoUsers.CreatedCount == 0
            ? "未创建演示账号"
            : $"已创建 {demoUsers.CreatedCount} 个演示账号（test/test1 初始密码 {InstallSeedData.DemoUserPassword}）";
        if (demoUsers.Credentials.Count > 0)
        {
            demoMessage += "；" + string.Join("；", demoUsers.Credentials.Select(
                credential => $"共享账号 {credential.UserName} 初始密码 {credential.Password}（仅本次展示，请立即分发并妥善保存）"));
        }

        return $"{adminMessage}；{demoMessage}";
    }

    private async Task MarkInstallCompletedAsync(InstallSpec spec, CancellationToken cancellationToken)
    {
        using var fsql = BuildInstallSql(spec.Database);
        var now = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var existing = await fsql.Select<SysConfig>()
            .Where(config => config.ConfigKey == InstallSeedData.InstallTimeKey)
            .FirstAsync(cancellationToken);
        if (existing is null)
        {
            await fsql.Insert(new SysConfig
            {
                ConfigId = 1761700000000000005L,
                ConfigName = "安装完成时间",
                ConfigKey = InstallSeedData.InstallTimeKey,
                ConfigValue = now,
                ConfigType = SystemConstants.Yes,
                Remark = "系统安装完成后写入，用于识别数据库是否已完成安装",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SuperAdminUserId,
                CreateTime = DateTime.UtcNow
            }).ExecuteAffrowsAsync(cancellationToken);
            return;
        }

        await fsql.Update<SysConfig>()
            .Set(config => config.ConfigValue, now)
            .Set(config => config.UpdateTime, DateTime.UtcNow)
            .Set(config => config.UpdateBy, SystemConstants.SuperAdminUserId)
            .Where(config => config.ConfigId == existing.ConfigId)
            .ExecuteAffrowsAsync(cancellationToken);
    }

    // 配置写入

    /// <summary>
    /// 增量写入部署配置：覆盖 FreeSql / Redis 两节，并在全新安装时自动生成部署密钥（JWT 签名密钥、
    /// 字段加密口令）；其余键（运维手工添加）原样保留（合并逻辑见 <see cref="InstallConfigWriter"/>）。
    /// 现有文件无法解析时拒绝写入并保留原文件。返回本次是否生成了密钥。
    /// </summary>
    private async Task<bool> WriteConfigFileAsync(InstallSpec spec, CancellationToken cancellationToken)
    {
        var path = _options.ConfigFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var existingJson = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
        // 现有文件不是合法 JSON 时在此提前失败，避免覆盖人工配置
        var existing = InstallConfigWriter.ReadExisting(existingJson);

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
            },
            // 向量存储同节写入：DeepMerge 只覆盖下列键，保留运维添加的 CollectionPrefix / Rag 调优键
            ["ai"] = new Dictionary<string, object?>
            {
                ["vectorStore"] = new Dictionary<string, object?>
                {
                    ["provider"] = spec.VectorStore.Provider,
                    ["pgVectorConnectionString"] = spec.VectorStore.PgVectorConnectionString,
                    ["qdrantEndpoint"] = spec.VectorStore.QdrantEndpoint,
                    ["qdrantApiKey"] = spec.VectorStore.QdrantApiKey ?? string.Empty
                }
            }
        };

        var secretsProvisioned = ProvisionInstallSecrets(existing, overrides, spec);
        var content = InstallConfigWriter.Merge(existingJson, overrides);

        // 原子替换：先写临时文件再 Move，避免写入中断留下半个配置文件
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, content, Encoding.UTF8, cancellationToken);
        File.Move(temp, path, overwrite: true);

        if (secretsProvisioned)
        {
            Log.LogSecretsProvisioned(_logger, path);
        }

        return secretsProvisioned;
    }

    /// <summary>
    /// 部署密钥自动供给（docs/install-key-provisioning-plan.md）：部署配置已有 → 沿用既有值；
    /// 运行配置已提供（环境变量 / Development、Local 覆盖文件）→ 不落盘，由部署托管；
    /// 两者皆无 → 随机生成并写入。返回是否本次生成了密钥。
    /// </summary>
    private bool ProvisionInstallSecrets(IReadOnlyDictionary<string, object?> existing,
        Dictionary<string, object?> overrides, InstallSpec spec)
    {
        var signingKey = InstallSecretProvisioner.ResolveSigningKey(
            InstallSecretProvisioner.TryGetString(existing, "jwt", "issuerSigningKey"),
            _configuration.GetValue<string>("Jwt:IssuerSigningKey"));
        var encryptionPassword = InstallSecretProvisioner.ResolveEncryptionPassword(
            InstallSecretProvisioner.TryGetString(existing, "encryption", "password"),
            _configuration.GetValue<string>("Encryption:Password"));

        // 字段加密口令是数据绑定密钥：只有本次确定"新生成"时才需要既有加密数据防线
        if (encryptionPassword is not null)
        {
            EnsureNoExistingEncryptedData(spec);
            overrides["encryption"] = new Dictionary<string, object?> { ["password"] = encryptionPassword };
        }

        if (signingKey is not null)
        {
            overrides["jwt"] = new Dictionary<string, object?> { ["issuerSigningKey"] = signingKey };
        }

        return signingKey is not null || encryptionPassword is not null;
    }

    /// <summary>
    /// 加密数据防线：库中已有字段加密数据而部署配置缺少口令时，重新生成会使密文永久不可解密，拒绝写入。
    /// 以 sys_ai_model.api_key 作为加密数据存在的代理信号（安装种子不含 AI 模型密钥，信号可靠）。
    /// </summary>
    private void EnsureNoExistingEncryptedData(InstallSpec spec)
    {
        using var fsql = BuildInstallSql(spec.Database);
        var encryptedRows = Convert.ToInt64(fsql.Ado.ExecuteScalar(
            "SELECT COUNT(1) FROM sys_ai_model WHERE api_key IS NOT NULL AND api_key <> ''"), CultureInfo.InvariantCulture);
        if (encryptedRows > 0)
        {
            throw new ServiceException(
                "检测到数据库中已存在字段加密数据（sys_ai_model.api_key），但部署配置缺少字段加密口令。" +
                "重新生成口令会导致这些数据无法解密，已中止配置写入；请恢复原 appsettings.Install.json，" +
                "或在部署配置中手工注入原 Encryption:Password 后重试安装。");
        }
    }

    internal static string BuildRedisConfiguration(RedisSpec redis)
    {
        var builder = new StringBuilder();
        builder.Append(redis.Host).Append(':').Append(redis.Port);
        if (!string.IsNullOrEmpty(redis.Password))
        {
            if (!IsRedisPasswordRepresentable(redis.Password))
            {
                throw new ServiceException("缓存密码不能包含逗号、双引号或首尾空格（缓存连接串不支持转义）");
            }

            builder.Append(",password=").Append(redis.Password);
        }
        // 库号只经 Redis:Database 表达（安装写入同批的 "database" 键），连接串不再重复 defaultDatabase
        builder.Append(",abortConnect=false");
        return builder.ToString();
    }

    // 自检与报告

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
        // 声明了 PgVector 就必须真的可用：避免“装完静默降级”为内置存储（FR-1.15）
        if (string.Equals(spec.VectorStore.Provider, AiVectorStoreOptions.PgVector, StringComparison.Ordinal))
        {
            var vector = await ProbeVectorStoreAsync(spec.Database, spec.VectorStore, cancellationToken);
            if (!vector.Success)
            {
                throw new InstallStepException("verify", $"安装后自检未通过：PgVector 不可用（{vector.Message}）",
                    vector.Advice);
            }
        }

        // 期望集合按本次是否写入演示数据推导：关闭演示时演示菜单/字典不算"缺失"，
        // 但下面会反向检查目标库，防止同一失败目标从 true 切成 false 后残留演示内容却假报成功。
        var bundles = _seedSynchronizer.BuildBundles(spec.DemoData);
        var demoBundles = _seedSynchronizer.BuildBundles(true);
        var demoMenuIds = demoBundles.SelectMany(bundle => bundle.Data.Menus)
            .Where(menu => menu.Demo).Select(menu => menu.Id).Distinct().ToList();
        var demoDictTypes = demoBundles.SelectMany(bundle => bundle.Data.DictTypes)
            .Where(dictType => dictType.Demo).Select(dictType => dictType.Type).Distinct().ToList();
        var demoUserIds = InstallSeedData.DemoUsers.Select(user => user.Id).Distinct().ToList();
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
                // 红线：共享账号授权必须严格是白名单子集，出现白名单外授权即安装不自检通过
                var grantedDemoMenuIds = await fsql.Select<SysRoleMenu>()
                    .Where(roleMenu => roleMenu.RoleId == InstallSeedData.DemoViewerRoleId)
                    .ToListAsync(roleMenu => roleMenu.MenuId, cancellationToken);
                var grantedDemoPerms = await fsql.Select<SysMenu>()
                    .Where(menu => grantedDemoMenuIds.Contains(menu.MenuId))
                    .ToListAsync(menu => menu.Perms!, cancellationToken);
                var whitelist = InstallSeedData.DemoViewerMenuPerms.ToHashSet(StringComparer.Ordinal);
                var extra = grantedDemoPerms.Where(perms => !whitelist.Contains(perms)).Take(5).ToList();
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

    internal async Task WriteReportAsync(InstallState state, CancellationToken cancellationToken)
    {
        try
        {
            var report = BuildReport(state);
            var path = _options.ReportFile;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, ReportJsonOptions), Encoding.UTF8,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 报告文件只是运维辅助产物，安装状态已经落盘，写入失败不能反向把已安装改为失败。
            Log.LogWarning13(_logger, ex);
        }
    }

    private object BuildReport(InstallState? state)
    {
        var config = state?.LastConfig;
        return new
        {
            product = BrandingConstants.ProductName,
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
            demoData = state?.DemoData ?? false,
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
                },
            // 摘要只回显提供程序，不回显连接串与密钥
            vectorStore = state is null || state.VectorStoreProvider is null
                ? null
                : new { provider = state.VectorStoreProvider }
        };
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "安装种子落库失败：{Errors}")]
        public static partial void LogSeedFailed(ILogger logger, string errors);

        [LoggerMessage(Level = LogLevel.Warning, Message = "安装种子告警：{Warning}")]
        public static partial void LogSeedWarning(ILogger logger, string warning);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "已自动生成部署密钥（JWT 签名密钥、字段加密口令）并写入 {ConfigFile}，请立即备份该文件")]
        public static partial void LogSecretsProvisioned(ILogger logger, string configFile);

    }
}
