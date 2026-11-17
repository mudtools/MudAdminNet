namespace RuoYi.SharedKernel.Exceptions;

/// <summary>
/// 业务异常（对应源端 ServiceException，全局异常处理转统一 R 错误体，code 默认 500）。
/// </summary>
public class ServiceException : Exception
{
    /// <summary>业务错误码（默认系统内部错误）</summary>
    public int Code { get; set; } = Domain.HttpStatus.ERROR;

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

/// <summary>统一业务错误码约定（新增错误码须在契约回归中与源端 R 常量对齐）</summary>
public static class ErrorCodes
{
    /// <summary>系统警告消息</summary>
    public const int WARN = Domain.HttpStatus.WARN;
}