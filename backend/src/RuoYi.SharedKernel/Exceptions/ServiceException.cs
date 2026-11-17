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

/// <summary>
/// 业务警告（对应源 R.warn → code 601）：操作被业务规则拒绝但不算错误，
/// 前端按"警告"提示而非错误弹窗（如"默认部门,不允许删除"）。
/// </summary>
public class ServiceWarnException : ServiceException
{
    public ServiceWarnException(string message) : base(Domain.HttpStatus.WARN, message)
    {
    }
}

/// <summary>统一业务错误码约定（新增错误码须在契约回归中与源端 R 常量对齐）</summary>
public static class ErrorCodes
{
    /// <summary>系统警告消息</summary>
    public const int WARN = Domain.HttpStatus.WARN;
}