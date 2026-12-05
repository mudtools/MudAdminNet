namespace MudAdmin.Application.Ai.Ports;

/// <summary>记忆召回请求：<paramref name="AgentId"/> 为空表示只召回全局记忆。</summary>
public sealed record AiMemoryRecallRequest(
    long UserId,
    long? AgentId,
    string Query,
    int TopN,
    double MinScore);

/// <summary>召回命中的记忆（<paramref name="Score"/> 为余弦相似度与重要度加权后的综合分）。</summary>
public sealed record AiMemoryRecall(
    long Id,
    string MemoryType,
    string Content,
    double Score);

/// <summary>
/// 记忆召回端口（实现见 MudAdmin.Ai）：
/// 失败/超时/未启用一律返回空集合，由对话链路按"无记忆"继续，不击穿主回答。
/// </summary>
public interface IAiAgentMemoryRetriever
{
    /// <summary>按语义（无 Embedding 时退化关键词）召回当前用户的相关记忆</summary>
    Task<IReadOnlyList<AiMemoryRecall>> RecallAsync(AiMemoryRecallRequest request, CancellationToken ct = default);
}
