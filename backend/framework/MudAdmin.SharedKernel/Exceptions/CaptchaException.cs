namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>验证码错误异常（对应验证码校验失败）</summary>
public class CaptchaException(string message = "验证码错误或已失效") : ServiceException(Domain.HttpStatus.Error, message)
{
}
