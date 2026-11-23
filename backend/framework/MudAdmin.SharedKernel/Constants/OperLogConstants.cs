namespace MudAdmin.SharedKernel.Constants;

/// <summary>操作日志跨层交接常量（纯 BCL，不引入框架依赖）。</summary>
public static class OperLogConstants
{
    /// <summary>
    /// HttpContext.Items 错误标记键：异常过滤器/异常处理器/授权过滤器在写出 R 错误体前写入错误消息，
    /// 操作日志中间件据此优先判失败（HTTP 200 包装的业务异常不再被误记为成功）。
    /// </summary>
    public const string ErrorItemKey = "MudAdmin.OperLog.Error";
}