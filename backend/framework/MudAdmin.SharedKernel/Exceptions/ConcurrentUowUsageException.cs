namespace MudAdmin.SharedKernel.Exceptions;

/// <summary>
/// 同一 DI Scope 内的 Scoped 工作单元被并发逻辑流同时占用（编程错误）：
/// 需要并行的编排必须为每个分支 <c>IServiceScopeFactory.CreateAsyncScope()</c> 解析独立 Scope/UoW。
/// 全局映射 HttpStatus.Error + 统一系统文案，Error 日志标注并发误用。
/// </summary>
public class ConcurrentUowUsageException : Exception
{
    public ConcurrentUowUsageException(
        string message = "工作单元已被同一作用域内的其它逻辑流占用，请为并行分支创建独立作用域")
        : base(message)
    {
    }
}
