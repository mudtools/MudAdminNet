namespace MudAdmin.Modules.AiKnowledge.Dtos;

public sealed class AiKnowledgeBatchBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
}

/// <summary>单文档重跑：<c>ocrMode</c> / <c>parseProfile</c> 指定本次档位；留空表示保持文档当前值。</summary>
public sealed class AiKnowledgeReprocessBo
{
    public string? OcrMode { get; set; }

    /// <summary>外部解析档（local/mineru/docling）；留空表示不改动。</summary>
    public string? ParseProfile { get; set; }

    /// <summary>是否保留已有人工校对（默认保留）；置 false 时丢弃校对稿与未发布草稿。</summary>
    public bool? KeepProofread { get; set; }
}

/// <summary>批量重跑：文档集 + 本次解析档位（留空取库级默认）。</summary>
public sealed class AiKnowledgeBatchReprocessBo
{
    public IReadOnlyList<long> DocumentIds { get; set; } = [];
    public string? OcrMode { get; set; }

    /// <summary>是否保留已有人工校对（默认保留）；批量入口通常不传，由后端按默认策略处理。</summary>
    public bool? KeepProofread { get; set; }
}

/// <summary>全量重建索引：<c>ocrMode</c> 指定本次解析档位；留空表示取各库默认档位。</summary>
public sealed class AiKnowledgeRebuildAllIndexesBo
{
    public string? OcrMode { get; set; }
}

/// <summary>批量操作结果：部分成功语义，失败明细逐条返回（不静默吞错）。</summary>
public sealed record AiKnowledgeBatchResultVo(int Succeeded, IReadOnlyList<AiKnowledgeBatchFailure> Failures);

public sealed record AiKnowledgeBatchFailure(long DocumentId, string Reason);
