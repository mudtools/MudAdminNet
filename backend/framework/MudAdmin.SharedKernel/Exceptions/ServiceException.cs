namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>
/// 业务异常（对应源端 ServiceException，全局异常处理转统一 R 错误体，code 默认 500）。
/// </summary>
public class ServiceException : Exception
{
    /// <summary>业务错误码（默认系统内部错误）</summary>
    public int Code { get; set; } = Domain.HttpStatus.Error;

    public ServiceException()
    {
    }

    public ServiceException(string message) : base(message)
    {
    }

    public ServiceException(string message, Exception innerException) : base(message, innerException)
    {
    }

    public ServiceException(int code, string message) : base(message)
    {
        Code = code;
    }

    /// <summary>仅返回 message（源端 message 语义）</summary>
    public string GetMessage() => Message;
}
