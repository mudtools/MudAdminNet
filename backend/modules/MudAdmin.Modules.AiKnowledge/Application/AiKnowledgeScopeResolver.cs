using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application;

/// <summary>
/// 知识库作用域解析（对话侧唯一入口）。
/// <para>
/// 口径：
/// <list type="bullet">
/// <item>库不存在、或当前用户无 <c>ReadBit</c> → <c>scope_unavailable</c>，两者同文案，不泄露存在性；</item>
/// <item>库存在且可读但已停用 → 返回 <see cref="AiChatScope.IsDegraded"/>，由对话侧按无命中降级，不中断会话；</item>
/// <item><see cref="AiChatScope.KnowledgeIds"/> 恒为单元素，客户端无法提交集合。</item>
/// </list>
/// </para>
/// </summary>
public sealed class AiKnowledgeScopeResolver(
    IAiKnowledgeRepository repository,
    IAiKnowledgeAccessGuard accessGuard) : IKnowledgeScopeResolver
{
    /// <summary>召回参数：与智能体作用域同一默认（TopK=5 / 阈值=0.2 / 非严格无命中）。</summary>
    private static readonly AiAgentKnowledgeConfig DefaultRecall = new();

    public async Task<AiChatScope> ResolveAsync(long knowledgeBaseId, CancellationToken ct = default)
    {
        if (knowledgeBaseId <= 0)
        {
            throw Unavailable();
        }

        var knowledge = await repository.GetAsync(knowledgeBaseId, ct);
        if (knowledge is null
            || !await accessGuard.CanAccessAsync(knowledgeBaseId, AiKnowledgeResourceAccess.ReadBit, ct))
        {
            throw Unavailable();
        }

        return new AiChatScope(AiChatScopeKinds.Knowledge, knowledge.Id, [knowledge.Id], DefaultRecall,
            knowledge.Status != AiKnowledgeStatus.Enabled, knowledge.Name);
    }

    private static AiChatException Unavailable()
        => new(AiChatErrorCodes.ScopeUnavailable, "知识库不可用");
}
