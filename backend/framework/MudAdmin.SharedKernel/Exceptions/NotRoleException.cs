namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>无角色异常（对应 @SaCheckRole 校验失败 → HTTP 403）</summary>
public class NotRoleException(string message = "没有此角色权限") : ServiceException(Domain.HttpStatus.Forbidden, message)
{
}
