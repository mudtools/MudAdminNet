namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>无权限异常（对应 @SaCheckPermission 校验失败 → HTTP 403）</summary>
public class NotPermissionException : ServiceException
{
    public string? Permission { get; }

    public NotPermissionException(string message = "没有访问权限") : base(Domain.HttpStatus.Forbidden, message)
    {
    }

    public NotPermissionException(string? permission, string message = "没有访问权限") : base(Domain.HttpStatus.Forbidden, message)
    {
        Permission = permission;
    }
}
