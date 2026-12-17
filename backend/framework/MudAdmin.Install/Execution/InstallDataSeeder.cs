using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Security;
using MudAdmin.Domain.System;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Install;

/// <summary>安装期数据落库：基础组织/菜单/字典/客户端种子、管理员账号与演示数据。</summary>
public sealed partial class InstallDataSeeder(ModuleSeedSynchronizer seedSynchronizer, DemoDataSeeder demoSeeder,
    IPasswordVerifier passwordVerifier, InstallDatabaseProvisioner provisioner, ILogger<InstallDataSeeder> logger)
{
    /// <summary>打开本次安装目标库的写入连接（调用方负责释放）。</summary>
    public IFreeSql OpenInstallDatabase(InstallSpec spec) => provisioner.OpenInstallDatabase(spec.Database);

    /// <summary>写入基础种子（含声明式模块种子与登录客户端），并把分模块结果回写状态供报告展示。</summary>
    public async Task<string> SeedBaseDataAsync(InstallState state, InstallSpec spec, CancellationToken cancellationToken)
    {
        using var fsql = OpenInstallDatabase(spec);
        var now = DateTime.UtcNow;
        var createBy = SystemConstants.SuperAdminUserId;

        // 部门（只装结构骨架；演示部门由 DemoDataSeeder 负责）
        var deptSeeds = InstallSeedData.Depts.Where(d => !d.Demo).ToList();
        var deptIds = deptSeeds.Select(d => d.Id).ToArray();
        var existingDepts = await fsql.Select<SysDept>().Where(d => deptIds.Contains(d.DeptId))
            .ToListAsync(d => d.DeptId, cancellationToken);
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
        var existingPosts = await fsql.Select<SysPost>().Where(p => postIds.Contains(p.PostId))
            .ToListAsync(p => p.PostId, cancellationToken);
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
        if (!await fsql.Select<SysRole>().Where(r => r.RoleId == SystemConstants.SuperAdminRoleId)
            .AnyAsync(cancellationToken))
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

        // 演示组织数据（部门/岗位/角色/示例单据规则）：必须在模块种子同步之前写入，角色存在后才能拿到菜单授权
        DemoDataSeeder.DemoOrganizationResult? demoOrganization = null;
        if (spec.DemoData)
        {
            demoOrganization = await demoSeeder.SeedOrganizationAsync(fsql, cancellationToken);
        }

        // 声明式种子（菜单/字典/参数/授权）与模块自有表：与运行期"同步模块数据"共用同一实现。
        var seedResult = await seedSynchronizer.SyncAsync(fsql,
            new ModuleSeedSyncOptions(Trigger: "install", DisableOrphanedMenus: false, RunDemoData: spec.DemoData),
            cancellationToken);
        if (seedResult.Errors.Count > 0)
        {
            var detail = string.Join("；", seedResult.Errors);
            Log.LogSeedFailed(logger, detail);
            throw new InstallStepException(InstallSteps.Seed, $"基础数据初始化失败：{detail}",
                "请重试安装；若仍失败，请下载安装日志并联系技术支持。");
        }

        foreach (var warning in seedResult.Warnings)
        {
            Log.LogSeedWarning(logger, warning);
        }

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

    /// <summary>创建或按本次安装配置重置超级管理员，并在勾选演示时创建演示账号。</summary>
    public async Task<string> SeedAdminAsync(IFreeSql fsql, AdminSpec admin, bool demoData,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var passwordHash = passwordVerifier.Hash(admin.Password);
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

        // 管理员主部门关联行：种子直写库，必须补齐 sys_user_dept，否则按部门取人会漏掉超管
        var adminDeptId = adminUser?.DeptId ?? InstallSeedData.AdminDeptId;
        await EnsureAdminPrimaryDeptAsync(fsql, SystemConstants.SuperAdminUserId, adminDeptId, cancellationToken);

        // 演示账号（test/test1/共享账号）与"演示数据已写入"标记：只在本次勾选演示时创建，关闭时明确写入 false
        var demoUsers = demoData
            ? await demoSeeder.SeedUsersAsync(fsql, cancellationToken)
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

    /// <summary>补齐管理员主部门关联行（保持 sys_user.dept_id 与 is_primary 一致）。</summary>
    private static async Task EnsureAdminPrimaryDeptAsync(IFreeSql fsql, long userId, long deptId,
        CancellationToken cancellationToken)
    {
        if (deptId <= 0)
        {
            return;
        }

        var exists = await fsql.Select<SysUserDept>()
            .Where(row => row.UserId == userId && row.DeptId == deptId)
            .AnyAsync(cancellationToken);
        if (exists)
        {
            await fsql.Update<SysUserDept>()
                .Set(row => row.IsPrimary, SysUserDept.PrimaryFlag)
                .Where(row => row.UserId == userId && row.DeptId == deptId)
                .ExecuteAffrowsAsync(cancellationToken);
            return;
        }

        await fsql.Insert(new SysUserDept
        {
            UserId = userId,
            DeptId = deptId,
            IsPrimary = SysUserDept.PrimaryFlag
        }).ExecuteAffrowsAsync(cancellationToken);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "基础种子同步失败：{Detail}")]
        public static partial void LogSeedFailed(ILogger logger, string detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "基础种子同步告警：{Warning}")]
        public static partial void LogSeedWarning(ILogger logger, string warning);
    }
}
