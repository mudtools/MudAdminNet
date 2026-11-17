namespace RuoYi.Domain.System;

/// <summary>用户信息表（sys_user；源 Schema 原样保留，DbFirst 映射见 Infrastructure.EfMap）</summary>
public class SysUser : LogicalDeleteEntity
{
    /// <summary>用户ID</summary>
    public long UserId { get; set; }

    /// <summary>部门ID</summary>
    public long? DeptId { get; set; }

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
    public string? Status { get; set; } = "0";

    /// <summary>最后登录IP</summary>
    public string? LoginIp { get; set; } = string.Empty;

    /// <summary>最后登录时间</summary>
    public DateTime? LoginDate { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>是否管理员（领域规则：超级管理员 roleKey=superadmin 或 userId 匹配）</summary>
    public bool IsAdmin => UserId == SystemConstants.SUPER_ADMIN_USER_ID;

    /// <summary>停用账号（幂等；状态流转规则集中在领域内，登录/用户管理不再直接改 Status 字段）</summary>
    public void Disable()
    {
        if (Status == SystemConstants.DISABLE)
        {
            return;
        }
        Status = SystemConstants.DISABLE;
    }

    /// <summary>启用账号（幂等）</summary>
    public void Enable()
    {
        if (Status == SystemConstants.NORMAL)
        {
            return;
        }
        Status = SystemConstants.NORMAL;
    }

    /// <summary>记录登录信息（对应源 updateLoginInfo：IP + 时间）</summary>
    public void RecordLogin(string? ip, DateTime loginAt)
    {
        LoginIp = ip;
        LoginDate = loginAt;
    }
}