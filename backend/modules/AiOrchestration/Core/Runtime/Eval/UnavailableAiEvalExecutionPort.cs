using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 评测执行端口的进程内兜底：模块只依赖契约，真实实现由 <c>MudAdmin.AI</c> 装配并覆盖本注册。
/// 未装配时解析可用但调用即拒绝，避免静默以空结果污染回归报告。
/// </summary>
public sealed class UnavailableAiEvalExecutionPort : IAiEvalExecutionPort
{
    private const string Message =
        "未装配 IAiEvalExecutionPort（应由 MudAdmin.AI 提供按发布快照编译并驱动调度器的适配器）";

    /// <inheritdoc />
    public Task<AiEvalExecutionResult> ExecuteAsync(long agentId, long agentVersionId,
        AiEvalCaseInput input, AiEvalStrategy strategy, CancellationToken ct = default)
        => throw new InvalidOperationException(Message);
}
