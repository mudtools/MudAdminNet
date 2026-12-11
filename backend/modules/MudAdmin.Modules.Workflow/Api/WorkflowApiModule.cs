using System.Reflection;

namespace MudAdmin.Modules.Workflow;

/// <summary>Api 程序集入口：仅用于向宿主暴露 MVC ApplicationPart。</summary>
public static class WorkflowApiModule
{
    public static Assembly Assembly => typeof(WorkflowApiModule).Assembly;
}
