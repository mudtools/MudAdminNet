namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 会话历史行（读侧最小投影）：只承载上下文裁剪所需的字段，供预算算法脱离 ORM 实体单测。
/// </summary>
public sealed record AiChatHistoryRow(
    long Seq,
    string Role,
    string Content,
    string? AttachmentsJson,
    string? CitationsJson);
