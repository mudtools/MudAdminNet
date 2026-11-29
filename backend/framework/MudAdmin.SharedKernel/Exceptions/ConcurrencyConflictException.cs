namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>
/// 并发冲突（乐观锁 CAS 未命中）：对应源 MyBatis-Plus @Version 更新 0 行的语义，
/// 前端提示"数据已被他人修改，请刷新后重试"（警告码 601）。
/// </summary>
public class ConcurrencyConflictException : ServiceException
{
    public ConcurrencyConflictException(string message = "数据已被他人修改，请刷新后重试")
        : this(message, null)
    {
    }

    /// <param name="message">用户可见提示</param>
    /// <param name="errorCode">可选稳定字符串错误码，供前端区分冲突来源</param>
    protected ConcurrencyConflictException(string? message, string? errorCode)
        : base(Domain.HttpStatus.Warn, message ?? "数据已被他人修改，请刷新后重试")
        => ErrorCode = errorCode;
}
