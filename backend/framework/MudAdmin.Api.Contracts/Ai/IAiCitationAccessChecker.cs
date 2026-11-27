namespace MudAdmin.Api.Contracts.Ai;

/// <summary>历史引用重放前的知识可见性校验；无知识模块时仅保留无引用的结果</summary>
public interface IAiCitationAccessChecker
{
    Task<IReadOnlyList<AiChatCitation>> FilterAsync(long userId, long? agentId, long? agentVersionId,
        IReadOnlyList<AiChatCitation> citations, CancellationToken ct = default);
}
