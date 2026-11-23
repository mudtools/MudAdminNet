using RuoYi.Infrastructure.Persistence;
using RuoYi.Modules.Workflow.Application.Ports;

namespace RuoYi.Modules.Workflow.Persistence;

/// <summary>工作流 id 生成实现：复用基础设施 IdGen 雪花（workerId 分段与核心一致）。</summary>
public sealed class WorkflowIdGenerator : IWorkflowIdGenerator
{
    public long NextId() => SnowflakeId.NextId();
}
