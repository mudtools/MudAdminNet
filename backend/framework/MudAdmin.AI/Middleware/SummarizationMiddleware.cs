using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 会话摘要中间件：在 BeforeAgent 钩子内消费历史装配阶段冻结的压缩草稿，
/// 生成/复用摘要前缀并写入草稿（源头为历史装配阶段的摘要分支）。
/// 每次模型尝试执行一次，副作用（缓存写入、压缩审计）与旧实现完全一致。
/// </summary>
internal sealed class SummarizationMiddleware(
    AiHistoryAssembler historyAssembler) : IAiTurnMiddleware
{
    public int Order => 800;

    /// <inheritdoc />
    public async ValueTask<AiTurnAgentDraft> BeforeAgentAsync(AiTurnAttemptScope scope, AiTurnAgentDraft draft,
        CancellationToken ct)
    {
        var assembly = draft.History;
        if (assembly is null)
        {
            return draft;
        }

        draft.Summary = await historyAssembler.SummarizeAsync(assembly, draft.Preparation.Agent,
            draft.Model, scope.ToolScope.UserId, scope.ToolScope.SessionId, ct).ConfigureAwait(false);
        return draft;
    }
}
