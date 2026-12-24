using System.Reflection;

namespace MudAdmin.Modules.AiOrchestration;

/// <summary>Api 程序集入口：仅用于向宿主暴露 MVC ApplicationPart（编排控制器落 /ai 资源组）。</summary>
public static class AiOrchestrationApiModule
{
    /// <summary>本模块 Api 程序集。</summary>
    public static Assembly Assembly => typeof(AiOrchestrationApiModule).Assembly;
}
