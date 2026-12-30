using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 本地判定头：把内部 <see cref="IDecisionJudge"/> 契约适配到 <see cref="IDecisionHead"/> 端口。
/// 语义（intent/KeepTopN/side/批降级/熔断按模型键）全部留在 <see cref="DecisionJudge"/>，本适配器不复制逻辑；
/// 指标 head 标签由内部实现按 local 记录。
/// </summary>
internal sealed class LocalDecisionHead(IDecisionJudge inner) : IDecisionHead
{
    public Task<AiDecisionJudgeOutcome> JudgeAsync(AiDecisionJudgeRequest request,
        CancellationToken ct = default)
        => inner.JudgeAsync(request, ct);
}
