using MudAdmin.SharedKernel.Log;

namespace MudAdmin.SharedKernel.Web;

/// <summary>
/// 操作日志标记（对应源 @Log）。
/// 可标注在 Controller（模块标题，业务类型按请求方法推导）或 Action（标题 + 显式业务类型）。
/// 由宿主 OperLogMiddleware 在响应完成后发布 OperLogEvent，异步落库 sys_oper_log。
/// 查询类端点（GET/HEAD/OPTIONS）只有 Action 级显式标注才会记录。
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

    /// <summary>
    /// 细粒度动作名（如"重置密码""分配角色""清空数据"）：列表与导出按「模块 · 动作」展示，
    /// 让运维不必解码请求体即可判断"做了什么"。
    /// </summary>
    public string? Action { get; set; }

    /// <summary>目标对象类型（如"用户""字典数据"），与 <see cref="TargetRouteKey"/> 配合定位操作对象</summary>
    public string? Target { get; set; }

    /// <summary>
    /// 路由中承载对象标识的参数名；缺省按 id → ids → *Id 的顺序自动探测。
    /// 用于显式声明非约定命名的路由（如 /system/user/{userId}）。
    /// </summary>
    public string? TargetRouteKey { get; set; }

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
