namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 会话上下文读取规格：身份段（会话 / 模型 / 智能体版本 / 作用域）+ 预算段（活跃窗口、轮次、字符、token、压缩策略）。
/// 端口签名统一以本对象传参，避免十余个参数按位置平铺导致的调用错位。
/// </summary>
public sealed record AiChatContextSpec(
    long UserId,
    string SessionId,
    string ModelKey,
    long? AgentId,
    long? AgentVersionId,
    string ScopeKind,
    long ScopeId)
{
    /// <summary>当前时间（UTC）：判定会话是否超过活跃窗口。</summary>
    public DateTime NowUtc { get; init; }

    /// <summary>活跃窗口：最后消息早于 NowUtc - IdleWindow 即视为超窗。</summary>
    public TimeSpan IdleWindow { get; init; }

    /// <summary>上下文最多加载的轮次数（用户 + 助手各计一条消息）。</summary>
    public int MaxTurns { get; init; }

    /// <summary>历史可用字符预算。</summary>
    public int MaxChars { get; init; }

    /// <summary>历史可用 token 预算；0 表示不参与裁剪（退化为字符口径）。</summary>
    public int MaxTokens { get; init; }

    /// <summary>压缩策略：触发摘要压缩的水位与目标；null 表示只按预算被动裁剪。</summary>
    public AiCompactionPolicy? Compaction { get; init; }
}
