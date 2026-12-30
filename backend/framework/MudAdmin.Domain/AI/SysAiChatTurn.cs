using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.AI;

/// <summary>
/// AI 会话消息（sys_ai_chat_turn；docs/需求说明-05-AI.md）：
/// 用户与助手<b>各一行</b>，按 <see cref="Seq"/> 严格递增；一轮的两行在产出后一次性写入，失败/零产出不落库。
/// <para>
/// 本表不继承 <c>LogicalDeleteEntity</c>：轮次没有独立删除语义，回滚/删除会话时物理删除，
/// 避免 del_flag 全局过滤器影响 seq 计算与历史加载。
/// </para>
/// </summary>
public class SysAiChatTurn : AuditableEntity
{
    /// <summary>用户消息角色</summary>
    public const string RoleUser = "user";

    /// <summary>助手消息角色</summary>
    public const string RoleAssistant = "assistant";

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>所属会话主键（非 SessionId：避免字符串关联与越权拼接）</summary>
    public long SessionPk { get; set; }

    /// <summary>会话内消息级序号（user=1，assistant=2，依次递增）</summary>
    public int Seq { get; set; }

    /// <summary>写入时的上下文代际；历史加载只取会话当前代际</summary>
    public int ContextGeneration { get; set; }

    /// <summary>角色（仅 user/assistant）</summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>消息正文（仅附件时为空串，绝不因正文为空而丢弃该轮）</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>附件元数据 JSON（只存 ossId/名称/类型，<b>绝不</b>存字节）</summary>
    public string? AttachmentsJson { get; set; }

    /// <summary>实际服务模型（助手行填写；用户行为空）</summary>
    public string? ModelKey { get; set; }

    /// <summary>降级来源模型（助手行在降级时填写）</summary>
    public string? DegradedFrom { get; set; }

    /// <summary>输入 token（助手行）</summary>
    public int InputTokens { get; set; }

    /// <summary>输出 token（助手行）</summary>
    public int OutputTokens { get; set; }

    /// <summary>本轮耗时毫秒（助手行）</summary>
    public int DurationMs { get; set; }

    /// <summary>知识引用元数据 JSON（仅助手行；历史重放前重新鉴权）</summary>
    public string? CitationsJson { get; set; }

    /// <summary>引用审计摘要 JSON（仅助手行；只含计数与档位，绝不含正文/片段）</summary>
    public string? CitationAuditJson { get; set; }

    /// <summary>思考内容（仅助手行；Ai:Reasoning:Persist 默认开启并可按上限截断，关闭后不落库）</summary>
    public string? ReasoningContent { get; set; }

    // ── 回答反馈（仅助手行；用户行恒为空。反馈随轮次物理删除，无独立反馈表）──

    /// <summary>反馈评级：good/bad；未反馈为 null</summary>
    public string? FeedbackRating { get; set; }

    /// <summary>点踩原因标签 JSON 数组（最多 3 个稳定码，见 AiFeedbackReasons）</summary>
    public string? FeedbackReasonTagsJson { get; set; }

    /// <summary>反馈备注（纯文本，服务端裁剪后 ≤200 字符）</summary>
    public string? FeedbackComment { get; set; }

    /// <summary>最近一次反馈时间（UTC）</summary>
    public DateTime? FeedbackTime { get; set; }
}
