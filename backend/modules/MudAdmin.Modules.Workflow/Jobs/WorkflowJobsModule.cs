using System.Reflection;

namespace MudAdmin.Modules.Workflow.Jobs;

/// <summary>Jobs 程序集入口：仅用于向调度端声明本模块执行器所在程序集。</summary>
public static class WorkflowJobsModule
{
    public static Assembly Assembly => typeof(WorkflowJobsModule).Assembly;
}
