using System.Security.Cryptography;

using FreeSql;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Security;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.Seeding;

/// <summary>
/// 安装演示数据包：部门/岗位/角色/账号/示例单据规则，以及各模块自己的示例业务数据（如示例流程）。
/// <para>
/// 只由两个入口调用：安装向导勾选"写入演示数据"，或管理端「模块数据 → 导入演示数据」。
/// 运行期缺补同步（<c>Seeds:AutoSync</c>）永远不会调用本类，避免用户删除演示数据后又被复活。
/// </para>
/// <para>全部写入按固定主键"缺则补"，重复执行幂等；已存在的行保留用户修改。</para>
/// </summary>
public sealed partial class DemoDataSeeder(ModuleSeedSynchronizer synchronizer, ILogger<DemoDataSeeder> logger, IPasswordVerifier passwordVerifier) : IDisposable
{
    private readonly SemaphoreSlim _importGate = new(1, 1);
    private int _disposed;
    /// <summary>演示组织数据写入结果。</summary>
    public sealed record DemoOrganizationResult(int Depts, int Posts, int Roles, int BillRules);

    /// <summary>新建演示账号的初始凭据（仅创建当次返回，用于分发）。</summary>
    public sealed record DemoAccountCredential(string UserName, string Password);

    /// <summary>演示账号写入结果：新建/恢复条数 + 新建共享账号的一次性凭据。</summary>
    public sealed record DemoUserSeedResult(int CreatedCount, IReadOnlyList<DemoAccountCredential> Credentials);

    /// <summary>演示数据导入结果（安装摘要与管理端导入接口共用）。</summary>
    public sealed record DemoDataResult(
        int Depts,
        int Posts,
        int Roles,
        int BillRules,
        int Users,
        int Menus,
        int DictTypes,
        int DictData,
        int RoleMenus,
        bool AlreadyInstalled,
        IReadOnlyList<string> Messages);

    /// <summary>
    /// 写入演示组织数据（部门 → 岗位 → 角色 → 示例单据规则）。
    /// 安装期必须在模块种子同步之前调用，角色存在后才能拿到菜单授权。
    /// </summary>
    public async Task<DemoOrganizationResult> SeedOrganizationAsync(IFreeSql fsql, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var depts = await EnsureDeptsAsync(fsql, now, cancellationToken);
        var posts = await EnsurePostsAsync(fsql, now, cancellationToken);
        var roles = await EnsureRolesAsync(fsql, now, cancellationToken);
        var rules = await EnsureLeaveBillRuleAsync(fsql, now, cancellationToken);
        return new DemoOrganizationResult(depts, posts, roles, rules);
    }

    /// <summary>
    /// 写入演示账号（test/test1/demo）；已存在时保留原密码，已删除的演示账号会被恢复。
    /// 共享账号（<c>Password</c> 为空）创建时加密随机生成密码并随结果返回一次。
    /// </summary>
    public async Task<DemoUserSeedResult> SeedUsersAsync(IFreeSql fsql,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var created = 0;
        var credentials = new List<DemoAccountCredential>();
        foreach (var demo in InstallSeedData.DemoUsers)
        {
            // 含逻辑删除行：用户删掉演示账号后再点导入，应恢复该账号而不是用固定主键重复插入
            var existing = await fsql.Select<SysUser>()
                .DisableGlobalFilter()
                .Where(user => user.UserId == demo.Id)
                .FirstAsync(cancellationToken);
            if (existing is null)
            {
                var password = demo.Password ?? GenerateDemoPassword();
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
                    Password = passwordVerifier.Hash(password),
                    Status = SystemConstants.Normal,
                    Remark = string.IsNullOrWhiteSpace(demo.Password)
                        ? "公网演示站点共享账号，禁止自助修改密码"
                        : "安装向导演示账号，请及时修改密码",
                    DelFlag = "0",
                    CreateDept = InstallSeedData.AdminDeptId,
                    CreateBy = SystemConstants.SuperAdminUserId,
                    CreateTime = now
                }).ExecuteAffrowsAsync(cancellationToken);
                created++;
                if (string.IsNullOrWhiteSpace(demo.Password))
                {
                    credentials.Add(new DemoAccountCredential(demo.UserName, password));
                }
            }
            else if (existing.DelFlag != "0")
            {
                await fsql.Update<SysUser>()
                    .DisableGlobalFilter()
                    .Set(user => user.DelFlag, "0")
                    .Set(user => user.UpdateTime, now)
                    .Where(user => user.UserId == demo.Id)
                    .ExecuteAffrowsAsync(cancellationToken);
                created++;
            }

            var roleAssigned = await fsql.Select<SysUserRole>()
                .Where(userRole => userRole.UserId == demo.Id && userRole.RoleId == demo.RoleId)
                .AnyAsync(cancellationToken);
            if (!roleAssigned)
            {
                await fsql.Insert(new SysUserRole { UserId = demo.Id, RoleId = demo.RoleId })
                    .ExecuteAffrowsAsync(cancellationToken);
            }

            // 关联表与主部门冗余列必须同步存在，否则按部门取人（含兼职）会漏掉演示账号
            await EnsurePrimaryDeptAsync(fsql, demo.Id, demo.DeptId, cancellationToken);
        }

        return new DemoUserSeedResult(created, credentials);
    }

    /// <summary>共享账号随机密码字符集：去除易混淆字符（0/O/1/l/I）的大小写字母数字。</summary>
    private const string DemoPasswordAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";

    private static string GenerateDemoPassword()
        => RandomNumberGenerator.GetString(DemoPasswordAlphabet, InstallSeedData.DemoAccountPasswordLength);

    /// <summary>
    /// 演示管理员角色的白名单授权：只授 <see cref="InstallSeedData.DemoViewerMenuPerms"/> 列出的菜单，
    /// 缺则补、多不删（用户手工收敛的授权保留）；返回新增授权行数。
    /// </summary>
    public static async Task<int> SeedDemoViewerGrantsAsync(IFreeSql fsql, CancellationToken cancellationToken)
    {
        var roleExists = await fsql.Select<SysRole>()
            .DisableGlobalFilter()
            .Where(role => role.RoleId == InstallSeedData.DemoViewerRoleId)
            .AnyAsync(cancellationToken);
        if (!roleExists)
        {
            return 0;
        }

        var whitelist = InstallSeedData.DemoViewerMenuPerms.ToHashSet(StringComparer.Ordinal);
        var menuIds = (await fsql.Select<SysMenu>()
                .ToListAsync(menu => new { menu.MenuId, menu.Perms }, cancellationToken))
            .Where(menu => menu.Perms is not null && whitelist.Contains(menu.Perms))
            .Select(menu => menu.MenuId)
            .ToHashSet();
        if (menuIds.Count == 0)
        {
            return 0;
        }

        var granted = await fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == InstallSeedData.DemoViewerRoleId)
            .ToListAsync(roleMenu => roleMenu.MenuId, cancellationToken);
        var missing = menuIds.Except(granted).ToArray();
        if (missing.Length == 0)
        {
            return 0;
        }

        await fsql.Insert(missing.Select(menuId =>
                new SysRoleMenu { RoleId = InstallSeedData.DemoViewerRoleId, MenuId = menuId }))
            .ExecuteAffrowsAsync(cancellationToken);
        return missing.Length;
    }

    /// <summary>补齐用户主部门关联行（种子旁路了用例层，直接维护 sys_user_dept 不变量）。</summary>
    private static async Task EnsurePrimaryDeptAsync(IFreeSql fsql, long userId, long deptId,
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

    /// <summary>写入演示数据标记参数（<c>sys_config: sys.install.demoData</c>，缺则补、值不符则更新）。</summary>
    public static async Task MarkAppliedAsync(IFreeSql fsql, bool applied, CancellationToken cancellationToken)
    {
        var value = applied ? "true" : "false";
        var existing = await fsql.Select<SysConfig>()
            .Where(config => config.ConfigKey == InstallSeedData.DemoDataKey)
            .FirstAsync(cancellationToken);
        if (existing is null)
        {
            await fsql.Insert(new SysConfig
            {
                ConfigId = InstallSeedData.DemoDataConfigId,
                ConfigName = "安装演示数据",
                ConfigKey = InstallSeedData.DemoDataKey,
                ConfigValue = value,
                ConfigType = SystemConstants.Yes,
                Remark = "true=安装或手工导入过演示数据；运行期自动补种不会补演示数据",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SuperAdminUserId,
                CreateTime = DateTime.UtcNow
            }).ExecuteAffrowsAsync(cancellationToken);
            return;
        }

        if (!string.Equals(existing.ConfigValue, value, StringComparison.Ordinal))
        {
            await fsql.Update<SysConfig>()
                .Set(config => config.ConfigValue, value)
                .Where(config => config.ConfigKey == InstallSeedData.DemoDataKey)
                .ExecuteAffrowsAsync(cancellationToken);
        }
    }

    /// <summary>
    /// 完整导入（管理端入口）：组织 → 演示菜单/字典/授权 + 模块示例数据 → 演示账号 → 打标。
    /// 幂等：重复导入只补缺，不改用户已有数据。
    /// </summary>
    public async Task<DemoDataResult> SeedAsync(IFreeSql fsql, string trigger, CancellationToken cancellationToken)
        => await RunExclusiveAsync(() => SeedCoreAsync(fsql, trigger, cancellationToken), cancellationToken);

    internal async Task<DemoDataResult> SeedCoreAsync(IFreeSql fsql, string trigger,
        CancellationToken cancellationToken)
    {
        var alreadyInstalled = string.Equals(
            await fsql.Select<SysConfig>()
                .Where(config => config.ConfigKey == InstallSeedData.DemoDataKey)
                .FirstAsync(config => config.ConfigValue, cancellationToken),
            "true", StringComparison.Ordinal);

        var organization = await SeedOrganizationAsync(fsql, cancellationToken);

        var sync = await synchronizer.SyncAsync(fsql,
            new ModuleSeedSyncOptions(Trigger: trigger, DisableOrphanedMenus: false, RunDemoData: true),
            cancellationToken);
        if (sync.Errors.Count > 0)
        {
            var detail = string.Join("；", sync.Errors);
            Log.LogWarning2(logger, detail);
            throw new ServiceException($"演示数据导入失败：{detail}");
        }

        var users = await SeedUsersAsync(fsql, cancellationToken);
        // 共享账号已创建，白名单授权随之补齐；运行期补种不会走到这里（RunDemoData 恒为 false）
        await SeedDemoViewerGrantsAsync(fsql, cancellationToken);
        await MarkAppliedAsync(fsql, true, cancellationToken);

        var messages = sync.Modules
            .Where(module => !string.IsNullOrWhiteSpace(module.Message))
            .Select(module => $"{module.ModuleName}：{module.Message}")
            .ToList();
        messages.AddRange(users.Credentials.Select(
            credential => $"演示共享账号 {credential.UserName} 已创建，初始密码 {credential.Password}（仅本次展示，请立即分发并妥善保存）"));
        return new DemoDataResult(organization.Depts, organization.Posts, organization.Roles, organization.BillRules,
            users.CreatedCount, sync.MenuInserted, sync.DictTypeInserted, sync.DictDataInserted, sync.RoleMenuInserted,
            alreadyInstalled, messages);
    }

    internal async Task<T> RunExclusiveAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _importGate.WaitAsync(cancellationToken);
        try
        {
            return await action();
        }
        finally
        {
            _importGate.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _importGate.Dispose();
        }
    }

    private static async Task<int> EnsureDeptsAsync(IFreeSql fsql, DateTime now, CancellationToken cancellationToken)
    {
        var seeds = InstallSeedData.Depts.Where(dept => dept.Demo).ToList();
        if (seeds.Count == 0)
        {
            return 0;
        }

        var ids = seeds.Select(dept => dept.Id).ToArray();
        // 含逻辑删除行：演示部门被删除后再次导入应恢复（清 del_flag），否则固定主键插入会报重复键
        var existing = await fsql.Select<SysDept>()
            .DisableGlobalFilter()
            .Where(dept => ids.Contains(dept.DeptId))
            .ToListAsync(cancellationToken);
        var existingIds = existing.Select(dept => dept.DeptId).ToHashSet();
        var revived = existing.Where(dept => dept.DelFlag != "0").Select(dept => dept.DeptId).ToArray();
        if (revived.Length > 0)
        {
            await fsql.Update<SysDept>()
                .DisableGlobalFilter()
                .Set(dept => dept.DelFlag, "0")
                .Set(dept => dept.UpdateTime, now)
                .Where(dept => revived.Contains(dept.DeptId))
                .ExecuteAffrowsAsync(cancellationToken);
        }

        var rows = seeds
            .Where(dept => !existingIds.Contains(dept.Id))
            .Select(dept => new SysDept
            {
                DeptId = dept.Id,
                ParentId = dept.ParentId,
                Ancestors = dept.Ancestors,
                DeptName = dept.Name,
                OrderNum = dept.Order,
                Status = SystemConstants.Normal,
                DelFlag = "0",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SuperAdminUserId,
                CreateTime = now
            }).ToList();
        if (rows.Count > 0)
        {
            await fsql.Insert(rows).ExecuteAffrowsAsync(cancellationToken);
        }

        return rows.Count + revived.Length;
    }

    private static async Task<int> EnsurePostsAsync(IFreeSql fsql, DateTime now, CancellationToken cancellationToken)
    {
        var seeds = InstallSeedData.Posts.Where(post => post.Demo).ToList();
        if (seeds.Count == 0)
        {
            return 0;
        }

        var ids = seeds.Select(post => post.Id).ToArray();
        var existing = await fsql.Select<SysPost>()
            .DisableGlobalFilter()
            .Where(post => ids.Contains(post.PostId))
            .ToListAsync(cancellationToken);
        var existingIds = existing.Select(post => post.PostId).ToHashSet();
        var revived = existing.Where(post => post.DelFlag != "0").Select(post => post.PostId).ToArray();
        if (revived.Length > 0)
        {
            await fsql.Update<SysPost>()
                .DisableGlobalFilter()
                .Set(post => post.DelFlag, "0")
                .Set(post => post.UpdateTime, now)
                .Where(post => revived.Contains(post.PostId))
                .ExecuteAffrowsAsync(cancellationToken);
        }

        var rows = seeds
            .Where(post => !existingIds.Contains(post.Id))
            .Select(post => new SysPost
            {
                PostId = post.Id,
                DeptId = post.DeptId,
                PostCode = post.PostCode,
                PostName = post.PostName,
                PostSort = post.Sort,
                Status = SystemConstants.Normal,
                Remark = post.Remark,
                DelFlag = "0",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SuperAdminUserId,
                CreateTime = now
            }).ToList();
        if (rows.Count > 0)
        {
            await fsql.Insert(rows).ExecuteAffrowsAsync(cancellationToken);
        }

        return rows.Count + revived.Length;
    }

    private static async Task<int> EnsureRolesAsync(IFreeSql fsql, DateTime now, CancellationToken cancellationToken)
    {
        var seeds = InstallSeedData.ExtraRoles.ToList();
        if (seeds.Count == 0)
        {
            return 0;
        }

        var ids = seeds.Select(role => role.Id).ToArray();
        var existing = await fsql.Select<SysRole>()
            .DisableGlobalFilter()
            .Where(role => ids.Contains(role.RoleId))
            .ToListAsync(cancellationToken);
        var existingIds = existing.Select(role => role.RoleId).ToHashSet();
        var revived = existing.Where(role => role.DelFlag != "0").Select(role => role.RoleId).ToArray();
        if (revived.Length > 0)
        {
            await fsql.Update<SysRole>()
                .DisableGlobalFilter()
                .Set(role => role.DelFlag, "0")
                .Set(role => role.UpdateTime, now)
                .Where(role => revived.Contains(role.RoleId))
                .ExecuteAffrowsAsync(cancellationToken);
        }

        var rows = seeds
            .Where(role => !existingIds.Contains(role.Id))
            .Select(role => new SysRole
            {
                RoleId = role.Id,
                RoleName = role.Name,
                RoleKey = role.Key,
                RoleSort = role.Sort,
                DataScope = role.DataScope,
                MenuCheckStrictly = true,
                DeptCheckStrictly = true,
                Status = SystemConstants.Normal,
                Remark = role.Remark,
                DelFlag = "0",
                CreateDept = InstallSeedData.RootDeptId,
                CreateBy = SystemConstants.SuperAdminUserId,
                CreateTime = now
            }).ToList();
        if (rows.Count > 0)
        {
            await fsql.Insert(rows).ExecuteAffrowsAsync(cancellationToken);
        }

        return rows.Count + revived.Length;
    }

    /// <summary>
    /// 示例请假流程用的单据规则（`LEAVE_APPLY`）与其计数器：没有规则时新增/提交直接报
    /// 「单据规则[LEAVE_APPLY]不存在」，只有规则没有计数器则报「计数器缺失」——两者都补齐才算可用。
    /// </summary>
    private async Task<int> EnsureLeaveBillRuleAsync(IFreeSql fsql, DateTime now, CancellationToken cancellationToken)
    {
        var code = InstallSeedCatalog.DemoLeaveBillRuleCode;
        var repaired = false;
        // 含逻辑删除行：规则被删除后再导入应恢复，避免固定主键插入冲突或规则编码唯一索引冲突
        var rule = await fsql.Select<SysBillRule>()
            .DisableGlobalFilter()
            .Where(item => item.RuleCode == code)
            .FirstAsync(cancellationToken);
        if (rule is null)
        {
            rule = SysBillRule.Create(
                code,
                "请假申请单号",
                "form",
                [
                    new BillCodeSegment { Kind = "literal", Value = "QJ" },
                    new BillCodeSegment { Kind = "date", Format = "yyyyMMdd" },
                    new BillCodeSegment { Kind = "serial", Width = 4, Start = 1, Step = 1, Reset = "daily" }
                ],
                SystemConstants.Yes,
                null,
                SystemConstants.Normal,
                0,
                "演示数据：示例请假流程（demo_leave）使用");
            rule.Id = InstallSeedData.DemoLeaveBillRuleId;
            rule.CreateDept = InstallSeedData.RootDeptId;
            rule.CreateBy = SystemConstants.SuperAdminUserId;
            rule.CreateTime = now;
            await fsql.Insert(rule).ExecuteAffrowsAsync(cancellationToken);
            repaired = true;
            Log.LogInformation1(logger, code);
        }
        else if (rule.DelFlag != "0")
        {
            await fsql.Update<SysBillRule>()
                .DisableGlobalFilter()
                .Set(item => item.DelFlag, "0")
                .Set(item => item.UpdateTime, now)
                .Where(item => item.RuleCode == code)
                .ExecuteAffrowsAsync(cancellationToken);
            repaired = true;
        }

        // 计数器按模板初始化（current_value = start - step），缺失时补建，修复“有规则没计数器”的半成品状态
        var sequenceExists = await fsql.Select<SysBillRuleSequence>()
            .Where(sequence => sequence.RuleId == rule.Id)
            .AnyAsync(cancellationToken);
        if (!sequenceExists)
        {
            var sequence = SysBillRuleSequence.CreateInitial(rule);
            // 仅当规则就是演示规则时使用固定计数器 ID，用户自建同编码规则走雪花主键
            if (rule.Id == InstallSeedData.DemoLeaveBillRuleId)
            {
                sequence.Id = InstallSeedData.DemoLeaveBillRuleSequenceId;
            }
            sequence.CreateDept = InstallSeedData.RootDeptId;
            sequence.CreateBy = SystemConstants.SuperAdminUserId;
            sequence.CreateTime = now;
            await fsql.Insert(sequence).ExecuteAffrowsAsync(cancellationToken);
            repaired = true;
        }

        return repaired ? 1 : 0;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "演示数据：已创建示例单据规则 {RuleCode}")]
        public static partial void LogInformation1(ILogger logger, string ruleCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "演示数据导入存在错误：{Errors}")]
        public static partial void LogWarning2(ILogger logger, string errors);
    }
}
