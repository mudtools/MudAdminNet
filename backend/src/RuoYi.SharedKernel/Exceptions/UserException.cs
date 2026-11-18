namespace RuoYi.SharedKernel.Exceptions;

/// <summary>用户状态异常（停用/删除/未找到等）</summary>
public class UserException(string message) : ServiceException(Domain.HttpStatus.ERROR, message)
{
}
