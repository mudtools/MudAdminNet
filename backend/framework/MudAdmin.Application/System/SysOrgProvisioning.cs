using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>
/// 系统组织写入端口实现：三方同步建号/建部门的唯一入口。
/// 后台执行不做数据范围校验，但保留超管保护、唯一性与内置角色约束；
/// 主部门冗余列与关联表在同一事务内一致更新；停用即撤销会话。
/// </summary>
public sealed partial class SysOrgProvisioning(
    ISysDeptRepository deptRepository,
    ISysUserRepository userRepository,
    ISysSocialRepository socialRepository,
    IUserSessionManager sessionManager,
    IPasswordVerifier passwordVerifier,
    ILogger<SysOrgProvisioning> logger) : ISystemOrgProvisioner
{
    public async Task<long> UpsertDeptAsync(OrgDeptUpsert upsert, CancellationToken ct = default)
    {
        if (upsert.LocalDeptId is { } deptId)
        {
            var entity = await deptRepository.GetAsync(deptId, ct)
                ?? throw new ServiceException($"待更新部门不存在：{deptId}");
            await ApplyParentAsync(entity, upsert.ParentDeptId, ct);
            entity.UpdateDetails(upsert.Name, null, upsert.OrderNum, upsert.LeaderUserId, upsert.Phone,
                upsert.Email, upsert.Enabled ? SystemConstants.Normal : SystemConstants.Disable);
            if (!await deptRepository.UpdateAsync(entity, ct))
            {
                throw new ConcurrencyConflictException();
            }

            return entity.DeptId;
        }

        var parentId = upsert.ParentDeptId;
        SysDept? parent = null;
        if (parentId > 0)
        {
            parent = await deptRepository.GetAsync(parentId, ct)
                ?? throw new ServiceException($"上级部门不存在：{parentId}");
        }

        // 插入前清理同父级同名墓碑行，避免唯一索引被已删数据占用
        await deptRepository.PurgeDeletedAsync(parentId, upsert.Name, ct);
        if (await deptRepository.ExistsByNameAsync(upsert.Name, parentId, null, ct))
        {
            throw new ServiceException($"部门名称已存在：{upsert.Name}");
        }

        var created = SysDept.Create(parentId, upsert.Name, null, upsert.OrderNum, upsert.LeaderUserId,
            upsert.Phone, upsert.Email, upsert.Enabled ? SystemConstants.Normal : SystemConstants.Disable,
            parent?.Ancestors);
        await deptRepository.AddAsync(created, ct);
        return created.DeptId;
    }

    public async Task MoveDeptAsync(long deptId, long parentDeptId, CancellationToken ct = default)
    {
        var entity = await deptRepository.GetAsync(deptId, ct)
            ?? throw new ServiceException($"待迁移部门不存在：{deptId}");
        await ApplyParentAsync(entity, parentDeptId, ct);
        if (!await deptRepository.UpdateAsync(entity, ct))
        {
            throw new ConcurrencyConflictException();
        }
    }

    public async Task SetDeptEnabledAsync(long deptId, bool enabled, CancellationToken ct = default)
    {
        var entity = await deptRepository.GetAsync(deptId, ct)
            ?? throw new ServiceException($"待停用部门不存在：{deptId}");
        if (enabled)
        {
            entity.Enable();
        }
        else
        {
            entity.Disable();
        }

        if (!await deptRepository.UpdateAsync(entity, ct))
        {
            throw new ConcurrencyConflictException();
        }
    }

    public async Task<OrgUserUpsertResult> UpsertUserAsync(OrgUserUpsert upsert, CancellationToken ct = default)
    {
        var warnings = new List<string>();
        if (upsert.LocalUserId is { } userId)
        {
            if (userId == SystemConstants.SuperAdminUserId)
            {
                throw new ServiceException("超管账号不允许三方同步修改");
            }

            var entity = await userRepository.GetAsync(userId, ct)
                ?? throw new ServiceException($"待更新用户不存在：{userId}");
            // 更新路径同样必须过不变量校验，否则空集合/主部门越界会直接落库
            ValidateDeptSet(upsert);
            var nickName = TrimNickName(upsert.NickName, warnings);
            var email = TrimEmail(upsert.Email, warnings);
            var phone = NormalizePhone(upsert.PhoneNumber, warnings);
            entity.UpdateDetails(upsert.UserName, nickName, upsert.PrimaryDeptId, null, email, phone,
                upsert.Gender, null, upsert.Enabled ? SystemConstants.Normal : SystemConstants.Disable, null,
                upsert.EmployeeNo);
            await EnsureUniqueAsync(entity, ct);
            await userRepository.ReplaceDeptsAsync(entity.UserId, upsert.DeptIds, upsert.PrimaryDeptId, ct);
            if (!await userRepository.UpdateAsync(entity, ct))
            {
                throw new ConcurrencyConflictException();
            }

            return new OrgUserUpsertResult(entity.UserId, false, warnings);
        }

        var createdName = TrimUserName(upsert.UserName, warnings);
        if (createdName.Length == 0)
        {
            return new OrgUserUpsertResult(0, false, [.. warnings, "账号名为空，无法创建"]);
        }

        if (await userRepository.ExistsByUserNameAsync(createdName, null, ct))
        {
            return new OrgUserUpsertResult(0, false, [.. warnings, $"账号名已被占用：{createdName}"]);
        }

        var createdNickName = TrimNickName(upsert.NickName, warnings);
        if ((await userRepository.ListByNickNamesAsync([createdNickName], ct)).Count > 0)
        {
            return new OrgUserUpsertResult(0, false, [.. warnings, $"昵称已存在：{createdNickName}"]);
        }

        var createdEmail = TrimEmail(upsert.Email, warnings);
        if (createdEmail is not null && await userRepository.ExistsByEmailAsync(createdEmail, null, ct))
        {
            return new OrgUserUpsertResult(0, false, [.. warnings, $"邮箱已存在：{createdEmail}"]);
        }

        var createdPhone = NormalizePhone(upsert.PhoneNumber, warnings);
        if (createdPhone is not null && await userRepository.ExistsByPhoneAsync(createdPhone, null, ct))
        {
            return new OrgUserUpsertResult(0, false, [.. warnings, $"手机号已存在：{createdPhone}"]);
        }

        var employeeNo = upsert.EmployeeNo is { Length: > 0 } no ? no : null;
        if (employeeNo is not null && await userRepository.ExistsByEmployeeNoAsync(employeeNo, null, ct))
        {
            return new OrgUserUpsertResult(0, false, [.. warnings, $"工号已存在：{employeeNo}"]);
        }

        ValidateDeptSet(upsert);
        var passwordHash = passwordVerifier.Hash(GenerateInitialPassword());
        var created = SysUser.Create(createdName, createdNickName, upsert.PrimaryDeptId, null, createdEmail,
            createdPhone, upsert.Gender, null, passwordHash,
            upsert.Enabled ? SystemConstants.Normal : SystemConstants.Disable, "三方同步创建", upsert.ManagerId,
            employeeNo);
        await userRepository.AddAsync(created, ct);
        await userRepository.ReplaceDeptsAsync(created.UserId, upsert.DeptIds, upsert.PrimaryDeptId, ct);
        Log.Created(logger, created.UserId, created.UserName);
        return new OrgUserUpsertResult(created.UserId, true, warnings);
    }

    public async Task SetUserEnabledAsync(long userId, bool enabled, CancellationToken ct = default)
    {
        var entity = await userRepository.GetAsync(userId, ct)
            ?? throw new ServiceException($"待停用用户不存在：{userId}");
        if (userId == SystemConstants.SuperAdminUserId)
        {
            throw new ServiceException("超管账号不允许三方同步停用");
        }

        if (enabled)
        {
            entity.Enable();
        }
        else
        {
            entity.Disable();
        }

        // 先持久化停用状态再撤销会话，避免 CAS 失败时已登出但账号仍启用
        if (!await userRepository.UpdateAsync(entity, ct))
        {
            throw new ConcurrencyConflictException();
        }

        if (!enabled)
        {
            await sessionManager.RevokeByUserAsync(userId, ct);
        }
    }

    public async Task<IReadOnlyList<long>> UpsertDeptsAsync(IReadOnlyCollection<OrgDeptUpsert> upserts,
        CancellationToken ct = default)
    {
        var ids = new List<long>(upserts.Count);
        foreach (var upsert in upserts)
        {
            ids.Add(await UpsertDeptAsync(upsert, ct));
        }

        return ids;
    }

    public async Task MoveDeptsAsync(IReadOnlyCollection<(long DeptId, long ParentDeptId)> moves,
        CancellationToken ct = default)
    {
        foreach (var (deptId, parentDeptId) in moves)
        {
            await MoveDeptAsync(deptId, parentDeptId, ct);
        }
    }

    public async Task SetDeptsEnabledAsync(IReadOnlyCollection<(long DeptId, bool Enabled)> items,
        CancellationToken ct = default)
    {
        foreach (var (deptId, enabled) in items)
        {
            await SetDeptEnabledAsync(deptId, enabled, ct);
        }
    }

    public async Task<IReadOnlyList<OrgUserUpsertResult>> UpsertUsersAsync(
        IReadOnlyCollection<OrgUserUpsert> upserts, CancellationToken ct = default)
    {
        var results = new List<OrgUserUpsertResult>(upserts.Count);
        foreach (var upsert in upserts)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                results.Add(await UpsertUserAsync(upsert, ct));
            }
            catch (Exception ex) when ((ex is ServiceException or DomainException) &&
                                       ex is not OrgSyncInvariantException)
            {
                // 单条字段级冲突不拖垮整批；部门集合/主部门等不变量破坏继续上抛触发整批回滚
                results.Add(new OrgUserUpsertResult(upsert.LocalUserId ?? 0, false, [ex.Message]));
            }
        }

        return results;
    }

    public async Task SetUsersEnabledAsync(IReadOnlyCollection<(long UserId, bool Enabled)> items,
        CancellationToken ct = default)
    {
        foreach (var (userId, enabled) in items)
        {
            await SetUserEnabledAsync(userId, enabled, ct);
        }
    }

    public async Task LinkSocialIdentityAsync(long userId, string source, string externalUserId, string? unionId,
        string? nickName, string? email, string? avatar, CancellationToken ct = default)
    {
        var authId = source + externalUserId;
        var existing = await socialRepository.GetByAuthIdAsync(authId, ct);
        if (existing is not null)
        {
            existing.UserId = userId;
            existing.UnionId = unionId;
            existing.NickName = nickName ?? string.Empty;
            existing.Email = email ?? string.Empty;
            existing.Avatar = avatar ?? string.Empty;
            await socialRepository.UpdateAsync(existing, ct);
            return;
        }

        var entity = new SysSocial
        {
            UserId = userId,
            AuthId = authId,
            Source = source,
            OpenId = externalUserId,
            UserName = string.Empty,
            NickName = nickName ?? string.Empty,
            Email = email ?? string.Empty,
            Avatar = avatar ?? string.Empty,
            AccessToken = string.Empty,
            UnionId = unionId
        };
        await socialRepository.AddAsync(entity, ct);
    }

    private async Task ApplyParentAsync(SysDept entity, long parentDeptId, CancellationToken ct)
    {
        if (entity.ParentId == parentDeptId)
        {
            return;
        }

        if (parentDeptId > 0)
        {
            var parent = await deptRepository.GetAsync(parentDeptId, ct)
                ?? throw new ServiceException($"上级部门不存在：{parentDeptId}");
            var oldAncestors = entity.Ancestors;
            entity.MoveTo(parent);
            await RebaseChildrenAsync(entity, oldAncestors, ct);
        }
        else
        {
            var oldAncestors = entity.Ancestors;
            entity.MoveToRoot();
            await RebaseChildrenAsync(entity, oldAncestors, ct);
        }
    }

    private async Task RebaseChildrenAsync(SysDept entity, string? oldAncestors, CancellationToken ct)
    {
        var children = await deptRepository.GetDescendantsAsync(entity.DeptId, ct);
        foreach (var child in children)
        {
            child.RebaseAncestors(oldAncestors, entity.Ancestors);
            if (!await deptRepository.UpdateAsync(child, ct))
            {
                throw new ConcurrencyConflictException();
            }
        }
    }

    private async Task EnsureUniqueAsync(SysUser entity, CancellationToken ct)
    {
        if (await userRepository.ExistsByUserNameAsync(entity.UserName, entity.UserId, ct))
        {
            throw new ServiceException($"账号名已被占用：{entity.UserName}");
        }

        if ((await userRepository.ListByNickNamesAsync([entity.NickName], ct)).Any(r => r.UserId != entity.UserId))
        {
            throw new ServiceException($"昵称已被占用：{entity.NickName}");
        }

        if (entity.Email is { Length: > 0 } && await userRepository.ExistsByEmailAsync(entity.Email, entity.UserId, ct))
        {
            throw new ServiceException($"邮箱已被占用：{entity.Email}");
        }

        if (entity.PhoneNumber is { Length: > 0 } &&
            await userRepository.ExistsByPhoneAsync(entity.PhoneNumber, entity.UserId, ct))
        {
            throw new ServiceException($"手机号已被占用：{entity.PhoneNumber}");
        }

        if (entity.EmployeeNo is { Length: > 0 } &&
            await userRepository.ExistsByEmployeeNoAsync(entity.EmployeeNo, entity.UserId, ct))
        {
            throw new ServiceException($"工号已被占用：{entity.EmployeeNo}");
        }
    }

    private static void ValidateDeptSet(OrgUserUpsert upsert)
    {
        if (upsert.DeptIds.Count == 0)
        {
            throw new OrgSyncInvariantException("同步用户必须至少归属一个部门");
        }

        if (!upsert.DeptIds.Contains(upsert.PrimaryDeptId))
        {
            throw new OrgSyncInvariantException("主部门必须包含在部门集合内");
        }
    }

    private static string TrimUserName(string userName, List<string> warnings)
    {
        var name = userName?.Trim() ?? string.Empty;
        if (name.Length > SysUser.MaxUserNameLength)
        {
            warnings.Add($"账号名超长已截断到 {SysUser.MaxUserNameLength} 字");
            name = name[..SysUser.MaxUserNameLength];
        }

        return name;
    }

    private static string TrimNickName(string nickName, List<string> warnings)
    {
        var value = nickName?.Trim() ?? string.Empty;
        if (value.Length > SysUser.MaxNickNameLength)
        {
            warnings.Add($"昵称超长已截断到 {SysUser.MaxNickNameLength} 字");
            value = value[..SysUser.MaxNickNameLength];
        }

        return value;
    }

    private static string? TrimEmail(string? email, List<string> warnings)
    {
        var value = email?.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (value.Length > SysUser.MaxEmailLength)
        {
            warnings.Add("邮箱超长已丢弃");
            return null;
        }

        return value;
    }

    private static string? NormalizePhone(string? phone, List<string> warnings)
    {
        var value = phone?.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (value.StartsWith("+86", StringComparison.Ordinal))
        {
            value = value[3..];
        }
        else if (value.StartsWith("86", StringComparison.Ordinal) && value.Length > 11)
        {
            value = value[2..];
        }

        if (value.Length > SysUser.MaxPhoneLength || !value.All(char.IsDigit))
        {
            warnings.Add("手机号格式非法已丢弃");
            return null;
        }

        return value;
    }

    private static string GenerateInitialPassword()
    {
        const string chars = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = new byte[20];
        global::System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return new string(bytes.Select(b => chars[b % chars.Length]).ToArray());
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "三方同步创建用户 userId={UserId} userName={UserName}")]
        public static partial void Created(ILogger logger, long userId, string userName);
    }
}
