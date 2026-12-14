namespace MudAdmin.Domain.System;

/// <summary>
/// 用户聚合（sys_user）。
/// 不变量与状态流转集中在工厂/行为内：账号长度 2–30、昵称 ≤30、邮箱 ≤50、手机号 ≤11；
/// 属性 setter 仅为 FreeSql 映射保留，业务代码一律走 <see cref="Create"/> 与行为方法。
/// </summary>
public class SysUser : ConcurrencyEntity, IAggregateRoot
{
    /// <summary>用户账号最小长度（源 @Size(min=2)）</summary>
    public const int MinUserNameLength = 2;

    /// <summary>用户账号长度上限（源 @Size(max=30)）</summary>
    public const int MaxUserNameLength = 30;

    /// <summary>用户昵称长度上限（源 @Size(max=30)）</summary>
    public const int MaxNickNameLength = 30;

    /// <summary>邮箱长度上限（源 @Size(max=50)）</summary>
    public const int MaxEmailLength = 50;

    /// <summary>手机号长度上限（源 @Size(max=11) + 手机号正则）</summary>
    public const int MaxPhoneLength = 11;

    /// <summary>工号长度上限（三方工号落点，应用层唯一）</summary>
    public const int MaxEmployeeNoLength = 64;

    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>主部门ID（冗余列；完整部门集合见 sys_user_dept）</summary>
    public long? DeptId { get; set; }

    /// <summary>工号（三方通讯录工号，账号认领键之一）</summary>
    public string? EmployeeNo { get; set; }

    /// <summary>直属上级用户 id（可空；工作流「直属上级/逐级审批」按汇报线解析，空则回退所属部门负责人）</summary>
    public long? ManagerId { get; set; }

    /// <summary>用户账号</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>用户昵称</summary>
    public string NickName { get; set; } = string.Empty;

    /// <summary>用户类型（sys_user系统用户）</summary>
    public string? UserType { get; set; } = "sys_user";

    /// <summary>用户邮箱</summary>
    public string? Email { get; set; } = string.Empty;

    /// <summary>手机号码</summary>
    public string? PhoneNumber { get; set; } = string.Empty;

    /// <summary>用户性别（0男 1女 2未知）</summary>
    public string? Gender { get; set; } = "0";

    /// <summary>头像地址（oss_id）</summary>
    public long? Avatar { get; set; }

    /// <summary>密码（BCrypt，兼容存量 hutool 哈希）</summary>
    public string? Password { get; set; } = string.Empty;

    /// <summary>账号状态（0正常 1停用）</summary>
    public string? Status { get; set; } = SystemConstants.Normal;

    /// <summary>最后登录IP</summary>
    public string? LoginIp { get; set; } = string.Empty;

    /// <summary>最后登录时间</summary>
    public DateTime? LoginDate { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否停用</summary>
    public bool IsDisabled => Status == SystemConstants.Disable;

    /// <summary>
    /// 新增用户（实体装配；密码已由用例哈希）。
    /// 角色/岗位关联由用例随后写入。
    /// </summary>
    public static SysUser Create(string? userName, string? nickName, long? deptId, string? userType,
        string? email, string? phoneNumber, string? gender, long? avatar, string? passwordHash, string? status,
        string? remark, long? managerId = null, string? employeeNo = null)
    {
        ValidateUserName(userName);
        ValidateNickName(nickName);
        ValidateContact(email, phoneNumber);
        ValidateEmployeeNo(employeeNo);

        return new SysUser
        {
            UserName = userName!,
            NickName = nickName!,
            DeptId = deptId,
            EmployeeNo = employeeNo,
            ManagerId = managerId,
            UserType = userType ?? "sys_user",
            Email = email,
            PhoneNumber = phoneNumber,
            Gender = gender ?? "0",
            Avatar = avatar,
            Password = passwordHash,
            Status = status ?? SystemConstants.Normal,
            Remark = remark
        };
    }

    /// <summary>
    /// 修改用户（与源 MP 默认 NOT_NULL 策略一致：null 字段不参与 SET）。
    /// 密码不在本方法内变更（重置密码走 <see cref="ResetPassword"/>）。
    /// </summary>
    public void UpdateDetails(string? userName, string? nickName, long? deptId, string? userType,
        string? email, string? phoneNumber, string? gender, long? avatar, string? status, string? remark,
        string? employeeNo = null)
    {
        ValidateUserName(userName);
        ValidateNickName(nickName);
        ValidateContact(email, phoneNumber);
        ValidateEmployeeNo(employeeNo);

        if (userName is not null)
        {
            UserName = userName;
        }
        if (nickName is not null)
        {
            NickName = nickName;
        }
        if (deptId.HasValue)
        {
            DeptId = deptId.Value;
        }
        if (userType is not null)
        {
            UserType = userType;
        }
        if (email is not null)
        {
            Email = email;
        }
        if (phoneNumber is not null)
        {
            PhoneNumber = phoneNumber;
        }
        if (gender is not null)
        {
            Gender = gender;
        }
        if (avatar.HasValue)
        {
            Avatar = avatar.Value;
        }
        if (status is not null)
        {
            Status = status;
        }
        if (remark is not null)
        {
            Remark = remark;
        }
        if (employeeNo is not null)
        {
            EmployeeNo = employeeNo;
        }
    }

    /// <summary>
    /// 变更主部门（只改冗余列；部门集合由仓储端口在同一事务内重建，
    /// 禁止调用方单独 SET dept_id 造成两处真相漂移）。
    /// </summary>
    public void ChangePrimaryDept(long? deptId)
    {
        DeptId = deptId;
    }

    /// <summary>设置直属上级（null 表示清空）；汇报环由用例层沿仓储链路校验</summary>
    public void ChangeManager(long? managerId)
    {
        if (managerId == UserId)
        {
            throw new DomainException("直属上级不能是本人");
        }
        ManagerId = managerId;
    }

    /// <summary>修改个人资料（昵称/头像/手机/邮箱/性别）</summary>
    public void UpdateProfile(string? nickName, long? avatar, string? phoneNumber, string? email, string? gender)
    {
        ValidateNickName(nickName);
        ValidateContact(email, phoneNumber);

        if (nickName is not null)
        {
            NickName = nickName;
        }
        if (avatar.HasValue)
        {
            Avatar = avatar.Value;
        }
        if (phoneNumber is not null)
        {
            PhoneNumber = phoneNumber;
        }
        if (email is not null)
        {
            Email = email;
        }
        if (gender is not null)
        {
            Gender = gender;
        }
    }

    /// <summary>重置密码（哈希值由用例提供）</summary>
    public void ResetPassword(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new DomainException("密码不能为空");
        }
        Password = passwordHash;
    }

    /// <summary>修改账号状态（源 changeStatus；C1：仅接受合法值，非法值显式拒绝）</summary>
    public void ChangeStatus(string? status)
    {
        if (status is null)
        {
            return;
        }
        if (status != SystemConstants.Normal && status != SystemConstants.Disable)
        {
            throw new DomainException("状态值非法");
        }
        Status = status;
    }

    /// <summary>停用账号（幂等）</summary>
    public void Disable()
    {
        Status = SystemConstants.Disable;
    }

    /// <summary>启用账号（幂等）</summary>
    public void Enable()
    {
        Status = SystemConstants.Normal;
    }

    /// <summary>记录登录信息（IP + 时间）</summary>
    public void RecordLogin(string? ip, DateTime loginAt)
    {
        LoginIp = ip;
        LoginDate = loginAt;
    }

    private static void ValidateUserName(string? userName)
    {
        if (userName is null)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(userName))
        {
            throw new DomainException("用户账号不能为空");
        }
        if (userName.Length is < MinUserNameLength or > MaxUserNameLength)
        {
            throw new DomainException($"用户账号长度必须在 {MinUserNameLength} 到 {MaxUserNameLength} 个字符之间");
        }
    }

    private static void ValidateNickName(string? nickName)
    {
        if (nickName is null)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(nickName))
        {
            throw new DomainException("用户昵称不能为空");
        }
        if (nickName.Length > MaxNickNameLength)
        {
            throw new DomainException($"用户昵称长度不能超过 {MaxNickNameLength} 个字符");
        }
    }

    private static void ValidateContact(string? email, string? phoneNumber)
    {
        if (email is { Length: > MaxEmailLength })
        {
            throw new DomainException($"邮箱长度不能超过 {MaxEmailLength} 个字符");
        }
        if (phoneNumber is { Length: > MaxPhoneLength })
        {
            throw new DomainException($"手机号长度不能超过 {MaxPhoneLength} 个字符");
        }
    }

    private static void ValidateEmployeeNo(string? employeeNo)
    {
        if (employeeNo is { Length: > MaxEmployeeNoLength })
        {
            throw new DomainException($"工号长度不能超过 {MaxEmployeeNoLength} 个字符");
        }
    }
}
