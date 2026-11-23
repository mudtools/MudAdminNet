namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>
/// 并发冲突（乐观锁 CAS 未命中）：对应源 MyBatis-Plus @Version 更新 0 行的语义，
/// 前端提示"数据已被他人修改，请刷新后重试"（警告码 601）。
/// </summary>
public class ConcurrencyConflictException(string message = "数据已被他人修改，请刷新后重试") : ServiceException(Domain.HttpStatus.Warn, message)
{
}
