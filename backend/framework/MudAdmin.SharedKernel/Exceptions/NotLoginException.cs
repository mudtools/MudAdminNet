namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>未登录异常（对应 sa-token NotLoginException → HTTP 401）</summary>
public class NotLoginException(string message = "未登录或登录已过期") : ServiceException(Domain.HttpStatus.Unauthorized, message)
{
}
