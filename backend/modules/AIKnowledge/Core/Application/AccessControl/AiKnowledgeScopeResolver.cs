using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.Modules.AiKnowledge.Application.Ports;

namespace MudAdmin.Modules.AiKnowledge.Application.AccessControl;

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
    IAiKnowledgeStore store,
    IAiKnowledgeAccessGuard accessGuard) : IKnowledgeScopeResolver
{
    public async Task<AiChatScope> ResolveAsync(long knowledgeBaseId, CancellationToken ct = default)
    {
        if (knowledgeBaseId <= 0)
        {
            throw Unavailable();
        }

        var knowledge = await store.GetAsync(knowledgeBaseId, ct);
        if (knowledge is null
            || !await accessGuard.CanAccessAsync(knowledgeBaseId, AiKnowledgeResourceAccess.ReadBit, ct))
        {
            throw Unavailable();
        }

        // 召回参数与智能体作用域同一默认（TopK=5 / 阈值=0.2 / 非严格无命中），
        // 唯一差异是重排模型取库级配置——这是库内问答读取该字段的唯一位置（不查模型可用性，交给检索器降级）。
        var recall = new AiAgentKnowledgeConfig(RerankModelKey: knowledge.RerankModelKey);
        return new AiChatScope(AiChatScopeKinds.Knowledge, knowledge.Id, [knowledge.Id], recall,
            knowledge.Status != AiKnowledgeStatus.Enabled, knowledge.Name);
    }

    private static AiChatException Unavailable()
        => new(AiChatErrorCodes.ScopeUnavailable, "知识库不可用");
}
