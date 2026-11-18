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

    /// <summary>
    /// 业务类型；为 null 时由中间件按路由/请求方法推导。
    /// 显式指定请使用带业务类型的构造函数（属性类型为可空枚举，不能作为特性命名参数）。
    /// </summary>
    public BusinessType? BusinessType { get; }

    /// <summary>显式指定业务类型（如导入/删除/生成代码等源端逐 Action 标注的种类）</summary>
    public OperLogAttribute(string title, BusinessType businessType) : this(title)
    {
        BusinessType = businessType;
    }

    /// <summary>是否保存请求参数（源 isSaveRequestData，默认 true）</summary>
    public bool IsSaveRequestData { get; set; } = true;

    /// <summary>是否保存响应结果（源 isSaveResponseData，默认 true）</summary>
    public bool IsSaveResponseData { get; set; } = true;

    /// <summary>不记录的请求参数名（源 excludeParamNames，逗号分隔）</summary>
    public string? ExcludeParamNames { get; set; }
}