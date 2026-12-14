namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 多轮查询改写：把带指代的追问改写为<b>独立、自包含</b>的检索查询。
/// 只服务知识检索，<b>不进入</b>对话 prompt——用户原文原样送模型，改写结果只替换
/// <c>AiKnowledgeRetrievalRequest.Question</c>。
/// 请求携带 <see cref="AiModelDescriptor"/>（智能体当前对话模型）以复用同一模型与配额口径。
/// </summary>
public sealed record ConversationTurn(string Role, string Content);

/// <summary>
/// 改写请求。<paramref name="RecentHistory"/> 为按时间正序排列的最近若干轮（只读，不写回会话）。
/// </summary>
public sealed record QueryCondenseRequest(
    AiModelDescriptor Model,
    string Question,
    IReadOnlyList<ConversationTurn> RecentHistory,
    int MaxOutputChars);

/// <summary>
/// 改写结果。<paramref name="Condensed"/>=false 表示未实际改写（跳过或降级），
/// 此时 <paramref name="Query"/> 必然等于原问题；<paramref name="Reason"/> 供日志与指标使用。
/// </summary>
public sealed record QueryCondenseResult(
    string Query,
    bool Condensed,
    string? Reason = null);

/// <summary>
/// 多轮查询改写端口。实现必须<b>绝不抛出</b>（调用方对话不得被改写失败击穿）：
/// 超时、异常、拒答、空输出一律降级为原问题。
/// </summary>
public interface IQueryCondenser
{
    Task<QueryCondenseResult> CondenseAsync(QueryCondenseRequest request, CancellationToken ct = default);
}
