using RuoYi.SharedKernel.Log;

namespace RuoYi.Api.Filters;

/// <summary>
/// 操作日志标记（对应源 @Log）。
/// 可标注在 Controller（模块标题，业务类型按请求方法推导）或 Action（标题 + 显式业务类型）。
/// 由 <see cref="Middleware.OperLogMiddleware"/> 在响应完成后发布 OperLogEvent，异步落库 sys_oper_log。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class OperLogAttribute(string title) : Attribute
{
    /// <summary>模块标题（源 @Log(title)）</summary>
    public string Title { get; } = title;

    /// <summary>业务类型；为 null 时由中间件按路由/请求方法推导</summary>
    public BusinessType? BusinessType { get; set; }

    /// <summary>是否保存请求参数（源 isSaveRequestData，默认 true）</summary>
    public bool IsSaveRequestData { get; set; } = true;

    /// <summary>是否保存响应结果（源 isSaveResponseData，默认 true）</summary>
    public bool IsSaveResponseData { get; set; } = true;

    /// <summary>不记录的请求参数名（源 excludeParamNames，逗号分隔）</summary>
    public string? ExcludeParamNames { get; set; }
}
