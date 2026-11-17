namespace RuoYi.SharedKernel.Exceptions;

/// <summary>未登录异常（对应 sa-token NotLoginException → HTTP 401）</summary>
public class NotLoginException : ServiceException
{
    public NotLoginException(string message = "未登录或登录已过期") : base(Domain.HttpStatus.UNAUTHORIZED, message)
    {
    }
}

/// <summary>无权限异常（对应 @SaCheckPermission 校验失败 → HTTP 403）</summary>
public class NotPermissionException : ServiceException
{
    public string? Permission { get; }

    public NotPermissionException(string message = "没有访问权限") : base(Domain.HttpStatus.FORBIDDEN, message)
    {
    }

    public NotPermissionException(string? permission, string message = "没有访问权限") : base(Domain.HttpStatus.FORBIDDEN, message)
    {
        Permission = permission;
    }
}

/// <summary>无角色异常（对应 @SaCheckRole 校验失败 → HTTP 403）</summary>
public class NotRoleException : ServiceException
{
    public NotRoleException(string message = "没有此角色权限") : base(Domain.HttpStatus.FORBIDDEN, message)
    {
    }
}

/// <summary>验证码错误异常（对应验证码校验失败）</summary>
public class CaptchaException : ServiceException
{
    public CaptchaException(string message = "验证码错误或已失效") : base(Domain.HttpStatus.ERROR, message)
    {
    }
}

/// <summary>用户状态异常（停用/删除/未找到等）</summary>
public class UserException : ServiceException
{
    public UserException(string message) : base(Domain.HttpStatus.ERROR, message)
    {
    }
}

/// <summary>
/// 并发冲突（乐观锁 CAS 未命中）：对应源 MyBatis-Plus @Version 更新 0 行的语义，
/// 前端提示"数据已被他人修改，请刷新后重试"（警告码 601）。
/// </summary>
public class ConcurrencyConflictException : ServiceException
{
    public ConcurrencyConflictException(string message = "数据已被他人修改，请刷新后重试")
        : base(Domain.HttpStatus.WARN, message)
    {
    }
}