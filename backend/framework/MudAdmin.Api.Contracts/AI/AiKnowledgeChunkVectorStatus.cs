namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 分段向量状态的闭合取值。仅 <see cref="Embedded"/> 与 <see cref="TruncatedEmbedded"/> 视为"有效向量块"，
/// 二者都必须同时满足维度与目标集合一致，缺向量块保留正文参与关键词通道、精确查找与编译旁路。
/// </summary>
public static class AiKnowledgeChunkVectorStatus
{
    /// <summary>完整输入嵌入成功（含完整输入缓存命中）。</summary>
    public const string Embedded = "embedded";

    /// <summary>阶梯裁剪后嵌入成功（含裁剪结果缓存命中还原）。</summary>
    public const string TruncatedEmbedded = "truncated_embedded";

    /// <summary>块数预算未派发。</summary>
    public const string SkippedBlocksBudget = "skipped_blocks_budget";

    /// <summary>时长预算耗尽未派发。</summary>
    public const string SkippedDurationBudget = "skipped_duration_budget";

    /// <summary>阶梯裁剪到地板仍被上游拒收。</summary>
    public const string FailedWindow = "failed_window";

    /// <summary>隐藏父行，不参与向量化。</summary>
    public const string NotApplicableHidden = "not_applicable_hidden";

    /// <summary>状态列宽上限；与 <c>ai_knowledge_chunk.vector_status</c> 对齐。</summary>
    public const int MaxLength = 24;

    /// <summary>判断是否为有效向量状态。</summary>
    public static bool IsValid(string? status)
        => status is Embedded or TruncatedEmbedded;
}

/// <summary>
/// 缺向量原因的闭合取值（块级 <c>vector_reason_code</c>）。用于治理统计与界面提示，
/// 与状态一一对应但更细：同一状态下可能有不同原因。
/// </summary>
public static class AiKnowledgeVectorReasonCodes
{
    /// <summary>块数预算未派发。</summary>
    public const string BlocksBudget = "blocks_budget";

    /// <summary>时长预算耗尽。</summary>
    public const string DurationBudget = "duration_budget";

    /// <summary>超窗且逐档裁剪到地板仍失败。</summary>
    public const string WindowExhausted = "window_exhausted";

    /// <summary>文件名向量不可用，导致该块未完成加权（仅日志/诊断可见）。</summary>
    public const string FileNameUnavailable = "filename_unavailable";

    /// <summary>原因码列宽上限；与 <c>ai_knowledge_chunk.vector_reason_code</c> 对齐。</summary>
    public const int MaxLength = 32;

    /// <summary>把任意原因文本归一到闭合集合内的展示标签；未知原因原样返回。</summary>
    public static string ToDisplayLabel(string? reasonCode) => reasonCode switch
    {
        BlocksBudget => "嵌入块数预算耗尽",
        DurationBudget => "嵌入时长预算耗尽",
        WindowExhausted => "超出模型窗口且裁剪失败",
        FileNameUnavailable => "文件名向量不可用",
        null or "" => "无",
        _ => reasonCode
    };
}
