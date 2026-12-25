using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Api.Filters;

/// <summary>异常 → 业务码/文案/稳定错误码的纯映射结果。</summary>
internal readonly record struct ExceptionResponse(int Code, string Message, string? ErrorCode);

/// <summary>
/// 异常响应唯一映射（MVC 过滤器与最外层异常中间件共用）：
/// 只做"异常 → (code, message, errorCode)"与客户端断开判定，日志分类与响应写入仍留在各自入口（框架差异）。
/// 禁止在两个入口各自再写一份异常类型 switch，否则同一异常会因抛出阶段不同而给出不同文案。
/// </summary>
internal static class ExceptionResponseMapper
{
    /// <summary>客户端断开（请求已取消）判定：不是服务端故障，响应也无法送达。</summary>
    public static bool IsClientAbort(Exception exception, HttpContext context)
        => exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested;

    /// <summary>
    /// 异常 → R 业务码/文案。带稳定错误码的 <see cref="ServiceException"/> 优先取资源词条，
    /// 词条未登记时回退异常自带的中文消息（不丢文案）。
    /// </summary>
    public static ExceptionResponse Map(Exception exception, IHostEnvironment env)
        => exception switch
        {
            NotLoginException e => new ExceptionResponse(HttpStatus.Unauthorized, e.Message, null),
            NotPermissionException e => new ExceptionResponse(HttpStatus.Forbidden, e.Message, null),
            NotRoleException e => new ExceptionResponse(HttpStatus.Forbidden, e.Message, null),
            DomainException e => new ExceptionResponse(HttpStatus.Warn, e.Message, null),
            ServiceException e => new ExceptionResponse(e.Code, ResolveServiceMessage(e), e.ErrorCode),
            // 事务类系统失败：口径与普通异常一致（Error + 生产统一 error.system，开发可见根因）
            TransactionAbortedException or ConcurrentUowUsageException => SystemFailure(exception, env),
            _ => SystemFailure(exception, env)
        };

    /// <summary>
    /// 稳定错误码优先取资源词条，未登记时回退异常自带的中文消息。
    /// </summary>
    private static string ResolveServiceMessage(ServiceException exception)
        => string.IsNullOrEmpty(exception.ErrorCode)
            ? exception.Message
            : MessageUtils.Message($"error.{exception.ErrorCode}", exception.Message);

    /// <summary>
    /// 系统级失败映射：生产环境统一 <c>error.system</c> 文案；开发/本地保留异常详情
    /// （事务中止额外拼入首次业务根因），便于定位而不泄漏给生产调用方。
    /// </summary>
    private static ExceptionResponse SystemFailure(Exception exception, IHostEnvironment env)
        => new(HttpStatus.Error, ResolveSystemMessage(exception, env), null);

    private static string ResolveSystemMessage(Exception exception, IHostEnvironment env)
    {
        if (!env.IsLocalOrDevelopment())
        {
            return MessageUtils.Message("error.system");
        }

        var detail = exception.Message;
        if (exception is TransactionAbortedException aborted && aborted.InnerException is not null)
        {
            detail += $"\n根因：{aborted.InnerException.Message}";
        }
        return $"{detail}\n{exception.StackTrace ?? string.Empty}";
    }
}
