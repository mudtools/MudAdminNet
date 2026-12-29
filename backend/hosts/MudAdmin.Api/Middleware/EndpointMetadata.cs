using System.Reflection;

using Microsoft.AspNetCore.Mvc.Controllers;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// 端点特性解析：Action 级优先，其次 Controller 级；非 MVC 端点直接取端点元数据。
/// 仅适用于「Action / Controller 两级语义一致」的特性；OperLog 因类级特性只对写操作生效，单独实现。
/// </summary>
internal static class EndpointMetadata
{
    public static TAttribute? Resolve<TAttribute>(HttpContext context) where TAttribute : Attribute
    {
        var metadata = context.GetEndpoint()?.Metadata;
        if (metadata is null)
        {
            return null;
        }

        var actionLevel = metadata.GetMetadata<TAttribute>();
        if (actionLevel is not null)
        {
            return actionLevel;
        }

        var descriptor = metadata.GetMetadata<ControllerActionDescriptor>();
        return descriptor?.MethodInfo.GetCustomAttributes(typeof(TAttribute), false)
                   .OfType<TAttribute>()
                   .FirstOrDefault()
               ?? descriptor?.ControllerTypeInfo.GetCustomAttributes(typeof(TAttribute), true)
                   .OfType<TAttribute>()
                   .FirstOrDefault();
    }

    /// <summary>
    /// 解析端点上的全部同类型特性（AllowMultiple=true 的场景，如多条 [RateLimit] 叠加）。
    /// 保持与 <see cref="Resolve{TAttribute}"/> 相同的优先级：Action 级非空时不再回退 Controller 级，
    /// 避免「类级默认 + 方法级覆盖」被叠加成双重限制。
    /// </summary>
    public static IReadOnlyList<TAttribute> ResolveAll<TAttribute>(HttpContext context) where TAttribute : Attribute
    {
        var metadata = context.GetEndpoint()?.Metadata;
        if (metadata is null)
        {
            return [];
        }

        var endpointLevel = metadata.OfType<TAttribute>().ToList();
        if (endpointLevel.Count > 0)
        {
            return endpointLevel;
        }

        var descriptor = metadata.GetMetadata<ControllerActionDescriptor>();
        var actionLevel = descriptor?.MethodInfo.GetCustomAttributes(typeof(TAttribute), false)
            .OfType<TAttribute>().ToList();
        if (actionLevel is { Count: > 0 })
        {
            return actionLevel;
        }

        return descriptor?.ControllerTypeInfo.GetCustomAttributes(typeof(TAttribute), true)
                   .OfType<TAttribute>().ToList()
               ?? [];
    }
}
