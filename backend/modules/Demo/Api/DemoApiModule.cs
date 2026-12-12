using System.Reflection;

namespace MudAdmin.Modules.Demo;

/// <summary>Api 程序集入口：仅用于向宿主暴露 MVC ApplicationPart。</summary>
public static class DemoApiModule
{
    public static Assembly Assembly => typeof(DemoApiModule).Assembly;
}
