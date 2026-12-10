using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Domain.System;

/// <summary>
/// 会话压缩审计（<c>sys_ai_chat_compaction</c>；PRD-23 §3.2）：
/// 记录每次"按比例触发的主动压缩"或"因预算被动裁剪"，供会话详情回溯。
/// <para>
/// 口径：<see cref="ThroughSeq"/> 表示被压缩历史覆盖到的轮次序号（含更早未加载轮次）；
/// <see cref="Source"/> 见 <see cref="SourceTrigger"/> / <see cref="SourcePassive"/>。本表追加写入、不改写。
/// </para>
/// </summary>
public sealed class SysAiChatCompaction : AuditableEntity
{
    /// <summary>摘要正文字符上限（与 <c>AiContextSummarizer.MaxSummaryChars</c> 同源）</summary>
    public const int MaxSummaryChars = 1_200;

    /// <summary>来源：达 token 阈值主动压缩（与 <c>AiCompactionSources.Trigger</c> 同值）</summary>
    public const string SourceTrigger = "trigger";

    /// <summary>来源：未达阈值但因字符预算被动裁剪（与 <c>AiCompactionSources.Passive</c> 同值）</summary>
    public const string SourcePassive = "passive";

    public long Id { get; set; }

    /// <summary>会话标识（不含用户维度；与 sys_ai_chat_session 对应）</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>归属用户（数据隔离）</summary>
    public long UserId { get; set; }

    /// <summary>实际服务的模型标识</summary>
    public string? ModelKey { get; set; }

    /// <summary>智能体 ID（可空）</summary>
    public long? AgentId { get; set; }

    /// <summary>智能体发布版本 ID（可空）</summary>
    public long? AgentVersionId { get; set; }

    /// <summary>被压缩历史覆盖到的轮次序号（含）</summary>
    public long ThroughSeq { get; set; }

    /// <summary>摘要正文</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>被裁剪的轮次数（已加载部分）</summary>
    public int DroppedTurns { get; set; }

    /// <summary>来源：trigger / passive（取值见 SourceTrigger / SourcePassive）</summary>
    public string Source { get; set; } = SourceTrigger;
}
