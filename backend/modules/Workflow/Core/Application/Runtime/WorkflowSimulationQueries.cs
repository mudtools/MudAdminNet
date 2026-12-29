using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>设计态模拟运行（只读）：按输入变量推演路径、命中分支与办理人</summary>
public sealed record SimulateFlowDefinitionQuery(long DefinitionId, Dictionary<string, object?>? Variables)
    : IQuery<WorkflowSimulationVo>;
