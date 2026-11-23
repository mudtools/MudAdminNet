using System.Reflection;

using Microsoft.AspNetCore.Mvc.Controllers;

namespace MudAdmin.Api.Helpers;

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
}
