using System.Reflection;

namespace MudAdmin.Modules.AiOrchestration.Jobs;

/// <summary>
/// Jobs 程序集入口：供执行端声明本模块托管服务所在程序集（编排恢复扫描等后台任务）。
/// </summary>
public static class AiOrchestrationJobsModule
{
    /// <summary>本模块 Jobs 程序集。</summary>
    public static Assembly Assembly => typeof(AiOrchestrationJobsModule).Assembly;
}
