namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>
/// 领域规则违例（不变量被破坏）。
/// 与 <c>ServiceException</c> 区分：后者是应用/接口层业务错误码载体，本异常只由领域行为方法抛出，
/// 由表示层统一映射为业务错误响应（默认 601 警告码）。
/// </summary>
public sealed class DomainException(string message) : Exception(message);