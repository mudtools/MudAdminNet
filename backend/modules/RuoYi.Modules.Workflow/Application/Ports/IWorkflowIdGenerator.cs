namespace RuoYi.Modules.Workflow.Application.Ports;

/// <summary>
/// 工作流运行时 id 生成端口（在线表单发起生成可读单号 <c>{form_code}-{雪花}</c>）。
/// 实现层复用 IdGen 雪花，应用层不感知具体算法。
/// </summary>
public interface IWorkflowIdGenerator
{
    long NextId();
}
