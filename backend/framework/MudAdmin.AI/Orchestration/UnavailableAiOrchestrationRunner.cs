using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 编排运行入口占位：模块未装配时保证 AI 宿主可解析端口，所有方法均返回“不接管”，
/// 由 <c>AiOrchestration</c> 模块以 Replace 注册真实实现。
/// </summary>
internal sealed class UnavailableAiOrchestrationRunner : IAiOrchestrationRunner
{
    /// <inheritdoc />
    public Task<AiOrchestrationDispatch?> TryDispatchStreamAsync(AiChatRequest request,
        AiOrchestrationPreparedRun? prepared = null, CancellationToken ct = default)
        => Task.FromResult<AiOrchestrationDispatch?>(null);

    /// <inheritdoc />
    public Task<AiChatReply?> TryDispatchAsync(AiChatRequest request,
        AiOrchestrationPreparedRun? prepared = null, CancellationToken ct = default)
        => Task.FromResult<AiChatReply?>(null);

    /// <inheritdoc />
    public Task<AiOrchestrationPendingSnapshot?> GetPendingSnapshotAsync(long runId,
        CancellationToken ct = default)
        => Task.FromResult<AiOrchestrationPendingSnapshot?>(null);

    /// <inheritdoc />
    public Task<AiOrchestrationResumeResult> ResumeAsync(long runId, AiOrchestrationResumeRequest request,
        CancellationToken ct = default)
        => Task.FromResult(new AiOrchestrationResumeResult(false, runId, "unavailable",
            AiChatErrorCodes.UpstreamError));
}
