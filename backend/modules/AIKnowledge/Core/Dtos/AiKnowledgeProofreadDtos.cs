namespace MudAdmin.Modules.AiKnowledge.Dtos;

/// <summary>OCR 校对编辑器工作区：基线元信息 + 当前页生效行载荷（服务端已合并草稿）。</summary>
public sealed class AiKnowledgeOcrProofreadWorkspaceVo
{
    public long KnowledgeId { get; set; }
    public long DocumentId { get; set; }
    public string FileName { get; set; } = "";

    /// <summary>人工校对生效状态：none / draft / active。</summary>
    public string ProofreadStatus { get; set; } = Domain.AiKnowledgeProofreadStatus.None;

    /// <summary>校对增量发布同步状态：idle / pending / processing / syncing / failed。</summary>
    public string ProofreadSyncStatus { get; set; } = Domain.AiKnowledgeProofreadSyncStatus.Idle;

    public string? ProofreadSyncError { get; set; }

    /// <summary>是否存在未终结的校对发布任务（待执行/处理中/向量同步中）。</summary>
    public bool HasActiveProofread { get; set; }

    public bool HasUnpublishedDraft { get; set; }

    /// <summary>草稿乐观锁版本；无校对稿时为 1。</summary>
    public int Version { get; set; } = 1;

    public int PageCount { get; set; }
    public int CurrentPage { get; set; }
    public IReadOnlyList<int> OcrPages { get; set; } = [];
    public IReadOnlyList<int> UnreadablePages { get; set; } = [];
    public IReadOnlyList<int> LowConfidencePages { get; set; } = [];
    public IReadOnlyList<int> ModifiedPages { get; set; } = [];
    public IReadOnlyList<int> ReviewedPages { get; set; } = [];
    public double? OcrAverageConfidence { get; set; }
    public double PageWidth { get; set; }
    public double PageHeight { get; set; }
    public double LowConfidenceThreshold { get; set; }
    public IReadOnlyList<AiKnowledgeOcrProofreadItemVo> Items { get; set; } = [];
}

/// <summary>工作区行项：可编辑行或锁定只读块。</summary>
public sealed class AiKnowledgeOcrProofreadItemVo
{
    public string ItemType { get; set; } = Application.OcrProofread.AiKnowledgeOcrProofreadShape.LineItemType;
    public string? OriginGroupKey { get; set; }
    public IReadOnlyList<string> OriginLineIds { get; set; } = [];
    public string Text { get; set; } = "";
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Right { get; set; }
    public double? Bottom { get; set; }
    public double? Score { get; set; }

    /// <summary>行来源：baseline / manual。</summary>
    public string Origin { get; set; } = Application.OcrProofread.AiKnowledgeOcrProofreadShape.OriginBaseline;

    public bool Modified { get; set; }

    /// <summary>重跑合并后位置待确认的黄标。</summary>
    public bool NeedsReview { get; set; }
    public string? LockedKind { get; set; }
    public bool ConvertibleTable { get; set; }

    /// <summary>可转换表格块的组内只读行明细，供前端本地展开为文本行；非表格块为空。</summary>
    public IReadOnlyList<AiKnowledgeOcrProofreadTableLineVo> TableLines { get; set; } = [];
}

/// <summary>锁定表格块内的只读行明细：仅用于「转为可编辑文本行」的本地预览与展开。</summary>
public sealed class AiKnowledgeOcrProofreadTableLineVo
{
    public string Text { get; set; } = "";
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Right { get; set; }
    public double? Bottom { get; set; }
    public double? Score { get; set; }
}

/// <summary>草稿保存结果：新版本号与变更页统计。</summary>
public sealed class AiKnowledgeOcrProofreadSaveResultVo
{
    public int Version { get; set; }
    public DateTime SavedAt { get; set; }
    public int ChangedPageCount { get; set; }
    public string ProofreadStatus { get; set; } = Domain.AiKnowledgeProofreadStatus.None;
}

/// <summary>校对发布结果：任务号与同步态。</summary>
public sealed class AiKnowledgeOcrProofreadPublishVo
{
    public long TaskId { get; set; }
    public string ProofreadSyncStatus { get; set; } = Domain.AiKnowledgeProofreadSyncStatus.Pending;
}

/// <summary>校对发布进度轮询快照。</summary>
public sealed class AiKnowledgeOcrProofreadStatusVo
{
    public string ProofreadStatus { get; set; } = Domain.AiKnowledgeProofreadStatus.None;
    public string ProofreadSyncStatus { get; set; } = Domain.AiKnowledgeProofreadSyncStatus.Idle;
    public string? ProofreadSyncError { get; set; }
    public bool HasActiveProofread { get; set; }
    public string? LatestTaskStatus { get; set; }
    public long? ActiveTaskId { get; set; }
}

/// <summary>原页渲染图快照：仅供控制器包装为文件响应。</summary>
public sealed record AiKnowledgeOcrProofreadPageImage(int Page, string MimeType, byte[] Bytes);

/// <summary>按页保存草稿请求：整页最终行序列 + 乐观锁版本。</summary>
public sealed class SaveAiKnowledgeProofreadPageBo
{
    public int Version { get; set; }
    public IReadOnlyList<ProofreadItemBo> Items { get; set; } = [];
}

/// <summary>校对编辑项入参：字段与落库形状一致，未知类型由校验器拒绝。</summary>
public sealed class ProofreadItemBo
{
    public string ItemType { get; set; } = "";
    public string? OriginGroupKey { get; set; }
    public IReadOnlyList<string> OriginLineIds { get; set; } = [];
    public string Text { get; set; } = "";
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Right { get; set; }
    public double? Bottom { get; set; }
    public double? Score { get; set; }
}

/// <summary>仅带版本的校对动作请求（发布/放弃/恢复机器原文）。</summary>
public sealed class AiKnowledgeProofreadVersionBo
{
    public int Version { get; set; }
}

/// <summary>页已核对标记请求。</summary>
public sealed class MarkAiKnowledgeProofreadPageReviewedBo
{
    public int Version { get; set; }
    public int Page { get; set; }
    public bool Reviewed { get; set; }
}
