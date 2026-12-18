using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 上下文裁剪结果：保留区与裁剪区均按时间正序；<paramref name="ThroughSeq"/> 为被裁剪历史覆盖到的最大 seq（0 表示无裁剪）；
/// <paramref name="Source"/> 区分主动压缩（trigger）与被动裁剪（passive），null 表示未发生裁剪。
/// </summary>
public sealed record AiContextSplit(
    IReadOnlyList<AiChatHistoryMessage> Kept,
    IReadOnlyList<AiChatHistoryMessage> Dropped,
    long ThroughSeq,
    string? Source);

/// <summary>
/// 上下文预算/压缩算法端口：输入历史行与预算，输出保留区/裁剪区/覆盖序号/压缩来源。
/// 纯算法、不触库，供会话存储与用量快照共用同一套裁剪口径。
/// </summary>
public interface IAiContextBudgetPlanner
{
    /// <summary>
    /// 按「触发比 → 目标水位」决定有效预算，再从最新往旧累加拆出保留区与裁剪区。
    /// 保底轮次之内的最近轮次无条件保留；携带附件的 user 消息不参与裁剪；悬空的 assistant 归入裁剪区。
    /// </summary>
    AiContextSplit Split(IReadOnlyList<AiChatHistoryRow> rows, int maxChars, int maxTokens,
        AiCompactionPolicy? policy);
}
