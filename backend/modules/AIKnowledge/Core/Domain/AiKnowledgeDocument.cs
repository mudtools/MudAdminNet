using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Events;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>知识库文档实体：记录文件来源、索引状态、向量同步状态与抽取诊断。</summary>
public sealed class AiKnowledgeDocument : LogicalDeleteEntity, IAggregateRoot
{
    /// <summary>文件名最大长度。</summary>
    public const int MaxFileNameLength = 255;

    /// <summary>文件类型标识最大长度。</summary>
    public const int MaxContentTypeLength = 150;

    /// <summary>错误信息最大长度。</summary>
    public const int MaxErrorLength = 2_000;

    /// <summary>运行标识长度上限（当前为 32 位无连字符 GUID，留冗余防止手工写入超长值）。</summary>
    public const int MaxRunIdLength = 64;

    /// <summary>业务编码列宽；与 <c>ai_knowledge_document.code</c> 对齐。</summary>
    public const int MaxCodeLength = 64;

    /// <summary>增强/抽取注记列宽（不可读页、乱码页、关键词增强失败等）。</summary>
    public const int MaxEnhanceNoteLength = 512;

    /// <summary>文档元数据 JSON 列宽；与 <c>ai_knowledge_document.meta_fields_json</c> 对齐。</summary>
    public const int MaxMetaFieldsLength = 8_000;

    /// <summary>OCR 页号清单列宽；与 <c>ocr_pages</c> / <c>unreadable_pages</c> 对齐。</summary>
    public const int MaxPageListLength = 1_024;

    /// <summary>降级原因汇总列宽：去重后按序截断（docs/需求说明-06-AI知识库.md）。</summary>
    public const int MaxDegradedReasonsLength = 500;

    /// <summary>解析档位列宽（local/mineru/docling）；与 <c>ai_knowledge_document.parse_profile</c> 对齐。</summary>
    public const int MaxParseProfileLength = 16;

    /// <summary>媒体元数据 JSON 列宽（附件 SHA256 清单等）；与 <c>media_meta_json</c> 对齐。</summary>
    public const int MaxMediaMetaLength = 8_000;

    /// <summary>人工切块边界 JSON 列宽；与 <c>manual_boundaries_json</c> 对齐。</summary>
    public const int MaxManualBoundariesLength = 8_000;

    /// <summary>文档主键。</summary>
    public long Id { get; set; }

    /// <summary>业务编码（全局唯一，仅展示；由系统内置编号规则生成，创建后不可修改）。</summary>
    public string Code { get; set; } = "";

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>
    /// 来源文档主键（文档中心导入）；<c>null</c> 表示"知识库内直传文档"。
    /// </summary>
    /// <remarks>
    /// 直传文档必须存 <c>NULL</c> 而不能沿用 0 哨兵：唯一索引
    /// <c>uk_ai_knowledge_document_source(source_document_id, knowledge_id)</c> 会把同一知识库下
    /// 多条 <c>source_document_id = 0</c> 的记录判成重复，导致"一个知识库只能上传一篇文档"。
    /// 在 NULL 语义下（PostgreSQL / MySQL / SQLite）多条直传文档互不冲突。
    /// </remarks>
    public long? SourceDocumentId { get; set; }

    /// <summary>对象存储主键。</summary>
    public long OssId { get; set; }

    /// <summary>文件名。</summary>
    public string FileName { get; set; } = "";

    /// <summary>文件类型标识。</summary>
    public string? ContentType { get; set; }

    /// <summary>文件字节数。</summary>
    public long FileSize { get; set; }

    /// <summary>文档归属用户主键。</summary>
    public long OwnerId { get; set; }

    /// <summary>索引状态（见 <see cref="AiKnowledgeDocumentStatus"/>）。</summary>
    public string Status { get; set; } = AiKnowledgeDocumentStatus.Pending;

    /// <summary>索引阶段（见 <see cref="AiKnowledgeIndexProgress"/>）；仅供前端展示进度，不参与状态判定。</summary>
    public int IndexStage { get; set; } = AiKnowledgeIndexProgress.StageIdle;

    /// <summary>索引完成度（0–100）；按阶段权重折算。</summary>
    public int IndexProgress { get; set; }

    /// <summary>用户请求取消：索引器在批次边界协作式收口为 <see cref="AiKnowledgeDocumentStatus.Cancelled"/>。</summary>
    public bool CancelRequested { get; set; }

    /// <summary>索引代次。</summary>
    public int IndexGeneration { get; set; } = 1;

    /// <summary>索引尝试次数。</summary>
    public int Attempts { get; set; }

    /// <summary>索引租约到期时间（UTC）。</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>
    /// 最近一次索引尝试的运行标识（不可变）；进度、失败与取消都按它关联，
    /// 旧尝试的迟到写入由代次 + 租约 + 运行标识三重 fencing 拦住。
    /// </summary>
    public string? LastRunId { get; set; }

    /// <summary>最近一次索引错误信息。</summary>
    public string? LastError { get; set; }

    /// <summary>抽取/增强注记（成功也可能有）；重新处理时清空。</summary>
    public string? EnhanceNote { get; set; }

    /// <summary>
    /// 文档级元数据（JSON 对象，键为库级 schema 声明的字段）；<c>null</c> 表示未抽取。
    /// <para>只用于检索前过滤，不进入分段正文与向量。</para>
    /// </summary>
    public string? MetaFieldsJson { get; set; }

    /// <summary>
    /// 上一次成功索引的 digest（文件内容 + 分块/增强/OCR 配置）；命中时可复用上一代分段，跳过解析与 LLM 增强。
    /// </summary>
    public string? IndexDigest { get; set; }

    /// <summary>本次成功索引是否由 OCR 产出文本。</summary>
    public bool OcrApplied { get; set; }

    /// <summary>由 OCR 产出文本的页码（逗号分隔，升序）；无则 <c>NULL</c>。</summary>
    public string? OcrPages { get; set; }

    /// <summary>未能识别文字的页码（逗号分隔，升序）；无则 <c>NULL</c>。</summary>
    public string? UnreadablePages { get; set; }

    /// <summary>
    /// 最近一次 OCR/解析失败的分类（<see cref="DocumentOcrFailureKind"/> 的字符串值）；
    /// 成功索引与重新索引前清空。用于运维台筛选「引擎不可用 / 预算耗尽 / 无文本 / 不支持 / 文件损坏」。
    /// </summary>
    public string? OcrFailureKind { get; set; }

    /// <summary>全篇 OCR 平均置信度（按字符数加权，无 OCR 行时为 <c>NULL</c>）；仅诊断提示，不参与索引判定。</summary>
    public double? OcrAverageConfidence { get; set; }

    /// <summary>低于阈值的识别行数（只报数、不删行）。</summary>
    public int LowConfidenceLines { get; set; }

    /// <summary>低置信页码（逗号分隔，升序，最多 50 个）；无则 <c>NULL</c>。</summary>
    public string? LowConfidencePages { get; set; }

    /// <summary>去重后的降级原因汇总（分号分隔，截断 500 字符）；无则 <c>NULL</c>。</summary>
    public string? DegradedReasons { get; set; }

    /// <summary>解析档位：Basic / Enhanced / Vision（见 <see cref="AiKnowledgeOcrMode"/>）。</summary>
    public string OcrMode { get; set; } = AiKnowledgeOcrMode.Default;

    /// <summary>
    /// 用户请求的解析档位（<see cref="AiKnowledgeParseProfile"/>）：创建/重处理时的原始选择，
    /// 索引期不再被生效值覆盖，供治理端对比「请求了什么」。
    /// </summary>
    public string RequestedParseProfile { get; set; } = AiKnowledgeParseProfile.Local;

    /// <summary>
    /// 实际生效的解析档位（<see cref="AiKnowledgeParseProfile"/>）：默认本地引擎；
    /// 请求外部档但调用失败回落时写 <see cref="AiKnowledgeParseProfile.Local"/>。
    /// </summary>
    public string ParseProfile { get; set; } = AiKnowledgeParseProfile.Local;

    /// <summary>
    /// 邮件/Epub 附件是否参与索引（默认参与）；关闭时只登记引用不解析，失败跳过也不影响正文。
    /// </summary>
    public bool AttachIndexEnabled { get; set; } = true;

    /// <summary>
    /// 媒体元数据 JSON（附件 OSS 键、字节数、SHA256 指纹等，供去重与 digest v2 归因）；
    /// 无附件或未启用时为 <c>null</c>。
    /// </summary>
    public string? MediaMetaJson { get; set; }

    /// <summary>
    /// 人工切块边界 JSON（字符区间数组，manual 预设用）；提交时先做结构校验，
    /// 索引期再用与 DSL 同一个坐标契约校验器结合全文校验。无人工边界时为 <c>null</c>。
    /// </summary>
    public string? ManualBoundariesJson { get; set; }

    /// <summary>已产出的分段数量。</summary>
    public int ChunkCount { get; set; }

    /// <summary>最近一次索引完成时间（UTC）。</summary>
    public DateTime? IndexedAt { get; set; }

    /// <summary>向量同步状态（见 <see cref="AiKnowledgeVectorSyncStatus"/>）。</summary>
    public string VectorSyncStatus { get; set; } = AiKnowledgeVectorSyncStatus.Pending;

    /// <summary>最近一次向量同步错误信息。</summary>
    public string? VectorSyncError { get; set; }

    /// <summary>已发布的向量目标主键。</summary>
    public long? PublishedTargetId { get; set; }

    /// <summary>人工校对状态（见 <see cref="AiKnowledgeProofreadStatus"/>）。</summary>
    public string ProofreadStatus { get; set; } = AiKnowledgeProofreadStatus.None;

    /// <summary>校对增量发布同步状态（见 <see cref="AiKnowledgeProofreadSyncStatus"/>）。</summary>
    public string ProofreadSyncStatus { get; set; } = AiKnowledgeProofreadSyncStatus.Idle;

    /// <summary>最近一次校对发布失败原因。</summary>
    public string? ProofreadSyncError { get; set; }

    /// <summary>当前已发布索引应用的人工载荷哈希；为空表示当前索引为纯机器文本。</summary>
    public string? ProofreadAppliedHash { get; set; }

    /// <summary>并发版本号。</summary>
    public int? Version { get; set; } = 1;

    /// <summary>新建知识库文档并校验标识、编码、文件与解析档位。</summary>
    public static AiKnowledgeDocument Create(long knowledgeId, long ossId, string fileName,
        string? contentType, long fileSize, long ownerId, string code, long? sourceDocumentId = null,
        string? ocrMode = null, string? parseProfile = null, bool attachIndexEnabled = true)
    {
        if (knowledgeId <= 0 || ossId <= 0 || sourceDocumentId is <= 0)
        {
            throw new DomainException("知识库、文件或源文档标识无效");
        }
        if (string.IsNullOrWhiteSpace(code) || code.Length > MaxCodeLength)
        {
            throw new DomainException($"知识库文档编码不能为空且不能超过 {MaxCodeLength} 个字符");
        }
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > MaxFileNameLength)
        {
            throw new DomainException("文件名不能为空且不能超过 255 个字符");
        }
        if (fileSize < 0)
        {
            throw new DomainException("文件大小不能为负数");
        }
        if (ocrMode is not null && !AiKnowledgeOcrMode.IsValid(ocrMode))
        {
            throw new DomainException($"未知的解析档位：{ocrMode}");
        }
        if (parseProfile is not null && !AiKnowledgeParseProfile.IsValid(parseProfile))
        {
            throw new DomainException($"未知的外部解析档位：{parseProfile}");
        }
        return new AiKnowledgeDocument
        {
            Code = code.Trim(),
            KnowledgeId = knowledgeId,
            // 直传文档（未传 sourceDocumentId）落库为 NULL，见 SourceDocumentId 注释。
            SourceDocumentId = sourceDocumentId,
            OssId = ossId,
            FileName = fileName,
            ContentType = contentType is { Length: > MaxContentTypeLength }
                ? throw new DomainException("文件类型标识过长") : contentType,
            FileSize = fileSize,
            OwnerId = ownerId,
            Status = AiKnowledgeDocumentStatus.Pending,
            IndexGeneration = 1,
            Attempts = 0,
            ChunkCount = 0,
            OcrMode = ocrMode is null ? AiKnowledgeOcrMode.Default : AiKnowledgeOcrMode.Normalize(ocrMode),
            ParseProfile = parseProfile is null
                ? AiKnowledgeParseProfile.Default
                : AiKnowledgeParseProfile.Normalize(parseProfile),
            // 请求档与生效档同源写入：索引期的回落只改 ParseProfile，请求值保留供治理端对比。
            RequestedParseProfile = parseProfile is null
                ? AiKnowledgeParseProfile.Default
                : AiKnowledgeParseProfile.Normalize(parseProfile),
            AttachIndexEnabled = attachIndexEnabled,
            Version = 1
        };
    }

    /// <summary>
    /// 登记索引请求事件：在插入/重跑落库前调用，由聚合根随事务提交写入发件箱，
    /// 使上传、导入与重跑即时进入调度；重复登记无害，Claim 租约天然幂等。
    /// </summary>
    public void MarkIndexRequested() => RaiseDomainEvent(new AiKnowledgeIndexRequestedEvent(Id));

    /// <summary>抢占待索引或索引失败的文档，置为 Processing 并重置进度与上次错误。</summary>
    public void Claim(int attempts, DateTime leaseUntilUtc)
    {
        // 已取消（Cancelled）是终态，只能经 Reprocess 回到 Pending 后才会被抢占，避免"取消了又被排队跑起来"。
        if (Status is not (AiKnowledgeDocumentStatus.Pending or AiKnowledgeDocumentStatus.Failed))
        {
            throw new DomainException("只有待索引或索引失败的文档可以被抢占");
        }
        Status = AiKnowledgeDocumentStatus.Processing;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending;
        Attempts = attempts;
        LeaseUntil = leaseUntilUtc;
        LastError = null;
        IndexStage = AiKnowledgeIndexProgress.StageIdle;
        IndexProgress = 0;
    }

    /// <summary>租约失效后重新抢占处理中的文档，仅续期租约并清空上次错误。</summary>
    public void Reclaim(DateTime nowUtc, DateTime leaseUntilUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Processing || LeaseUntil is null || LeaseUntil > nowUtc)
        {
            throw new DomainException("文档租约尚未失效，不能重新抢占");
        }
        LeaseUntil = leaseUntilUtc;
        LastError = null;
    }

    /// <summary>完成本地索引并写入结果，置为 Ready 且向量同步完成。</summary>
    public void Complete(int generation, long publishedTargetId, int chunkCount, DateTime indexedAtUtc,
        string? enhanceNote = null, string? metaFieldsJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, string? parseProfile = null,
        string? mediaMetaJson = null)
    {
        if (Status != AiKnowledgeDocumentStatus.Processing || generation != IndexGeneration
            || publishedTargetId <= 0)
        {
            throw new DomainException("文档索引代次已变化，不能完成旧任务");
        }
        Status = AiKnowledgeDocumentStatus.Ready;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        VectorSyncError = null;
        PublishedTargetId = publishedTargetId;
        ChunkCount = chunkCount;
        IndexedAt = indexedAtUtc;
        LeaseUntil = null;
        LastError = null;
        EnhanceNote = NormalizeNote(enhanceNote);
        MetaFieldsJson = NormalizeMetaFields(metaFieldsJson);
        IndexDigest = NormalizeDigest(indexDigest);
        ParseProfile = AiKnowledgeParseProfile.Normalize(parseProfile);
        MediaMetaJson = NormalizeMediaMeta(mediaMetaJson);
        ApplyDiagnostics(diagnostics);
        IndexStage = AiKnowledgeIndexProgress.StageCompleted;
        IndexProgress = 100;
        CancelRequested = false;
    }

    /// <summary>外部索引已就绪，置为 Ready 且等待向量同步发布。</summary>
    public void PrepareExternalIndex(long targetId, int chunkCount, DateTime indexedAtUtc,
        string? enhanceNote = null, string? metaFieldsJson = null, string? indexDigest = null,
        AiKnowledgeExtractionDiagnostics? diagnostics = null, string? parseProfile = null,
        string? mediaMetaJson = null)
    {
        if (Status != AiKnowledgeDocumentStatus.Processing || targetId <= 0)
        {
            throw new DomainException("文档正在索引或代次已变化");
        }
        Status = AiKnowledgeDocumentStatus.Ready;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Syncing;
        VectorSyncError = null;
        ChunkCount = chunkCount;
        IndexedAt = indexedAtUtc;
        LeaseUntil = null;
        LastError = null;
        EnhanceNote = NormalizeNote(enhanceNote);
        MetaFieldsJson = NormalizeMetaFields(metaFieldsJson);
        IndexDigest = NormalizeDigest(indexDigest);
        ParseProfile = AiKnowledgeParseProfile.Normalize(parseProfile);
        MediaMetaJson = NormalizeMediaMeta(mediaMetaJson);
        ApplyDiagnostics(diagnostics);
        IndexStage = AiKnowledgeIndexProgress.StageSyncing;
        CancelRequested = false;
    }

    /// <summary>发布外部向量代次，置向量同步为已完成并更新目标与发布时间。</summary>
    public void PublishExternalIndex(long targetId, DateTime publishedAtUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Ready || targetId <= 0)
        {
            throw new DomainException("文档尚未完成本地索引，不能发布向量代次");
        }
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Synced;
        VectorSyncError = null;
        PublishedTargetId = targetId;
        IndexedAt = publishedAtUtc;
    }

    /// <summary>标记向量同步失败并记录错误信息（按列宽截断）。</summary>
    public void MarkVectorSyncFailed(string errorMessage)
    {
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed;
        VectorSyncError = errorMessage.Length > MaxErrorLength
            ? errorMessage[..MaxErrorLength]
            : errorMessage;
    }

    /// <summary>索引失败：置为 Failed 并记录错误，释放租约。</summary>
    public void Fail(int generation, string errorMessage)
    {
        if (Status != AiKnowledgeDocumentStatus.Processing || generation != IndexGeneration)
        {
            throw new DomainException("文档索引代次已变化，不能写入旧任务结果");
        }
        Status = AiKnowledgeDocumentStatus.Failed;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Failed;
        LastError = errorMessage.Length > MaxErrorLength ? errorMessage[..MaxErrorLength] : errorMessage;
        VectorSyncError = LastError;
        LeaseUntil = null;
        IndexStage = AiKnowledgeIndexProgress.StageFailed;
        CancelRequested = false;
    }

    /// <summary>
    /// 请求取消：待处理/失败直接取消；处理中只打标，由索引器在批次边界收口
    /// （立即改写 Processing 会让进行中的完成命令把结果覆盖回来）。
    /// </summary>
    /// <returns>是否产生了需要持久化的状态变化；已取消或已请求取消时返回 false。</returns>
    public bool RequestCancel()
    {
        if (Status == AiKnowledgeDocumentStatus.Cancelled)
        {
            return false;
        }
        if (Status == AiKnowledgeDocumentStatus.Ready)
        {
            throw new DomainException("文档已完成索引，无需取消");
        }
        if (Status == AiKnowledgeDocumentStatus.Processing)
        {
            if (CancelRequested)
            {
                return false;
            }
            CancelRequested = true;
            return true;
        }

        Status = AiKnowledgeDocumentStatus.Cancelled;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending;
        VectorSyncError = null;
        LeaseUntil = null;
        LastError = null;
        CancelRequested = false;
        IndexStage = AiKnowledgeIndexProgress.StageIdle;
        IndexProgress = 0;
        return true;
    }

    /// <summary>索引器观察到取消请求后的收口：置 Cancelled 并释放租约，当前代次不发布任何分段。</summary>
    public void Cancel(int generation)
    {
        if (Status != AiKnowledgeDocumentStatus.Processing || generation != IndexGeneration)
        {
            throw new DomainException("文档索引代次已变化，不能取消");
        }
        Status = AiKnowledgeDocumentStatus.Cancelled;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending;
        VectorSyncError = null;
        LeaseUntil = null;
        LastError = null;
        CancelRequested = false;
        IndexStage = AiKnowledgeIndexProgress.StageIdle;
        IndexProgress = 0;
    }

    /// <summary>
    /// 重处理：递增代次并清空结果字段，但保留 digest/元数据/增强注记以便命中复用。
    /// <paramref name="ocrMode"/> 为本次解析档位，模式随文档持久化，digest 也包含该模式，
    /// 避免复用旧档位的解析结果。
    /// </summary>
    public void Reprocess(DateTime nowUtc, string ocrMode, string? parseProfile = null,
        bool keepProofread = false)
    {
        if (Status == AiKnowledgeDocumentStatus.Processing && LeaseUntil > nowUtc)
        {
            throw new DomainException("文档正在索引中，不能重复提交");
        }
        if (!AiKnowledgeOcrMode.IsValid(ocrMode))
        {
            throw new DomainException($"未知的解析档位：{ocrMode}");
        }
        Status = AiKnowledgeDocumentStatus.Pending;
        VectorSyncStatus = AiKnowledgeVectorSyncStatus.Pending;
        VectorSyncError = null;
        IndexGeneration++;
        Attempts = 0;
        LeaseUntil = null;
        LastRunId = null;
        LastError = null;
        OcrMode = AiKnowledgeOcrMode.Normalize(ocrMode);
        if (parseProfile is not null)
        {
            if (!AiKnowledgeParseProfile.IsValid(parseProfile))
            {
                throw new DomainException($"未知的解析档位：{parseProfile}");
            }
            RequestedParseProfile = AiKnowledgeParseProfile.Normalize(parseProfile);
            ParseProfile = AiKnowledgeParseProfile.Normalize(parseProfile);
        }
        // 媒体元数据属于上一代解析产物，必须清空，避免旧附件指纹误导去重与 digest 归因。
        MediaMetaJson = null;
        // EnhanceNote 必须保留：digest 命中时分段与关键词/问题一并复用，注记仍是这批字段的准确描述；
        // digest 未命中走完整重索引，Complete/PrepareExternal 会用本次结果覆盖它。
        ChunkCount = 0;
        IndexedAt = null;
        CancelRequested = false;
        IndexStage = AiKnowledgeIndexProgress.StageIdle;
        IndexProgress = 0;
        // OCR 诊断属于上一代结果，必须清空，避免旧页码误导治理端。
        OcrApplied = false;
        OcrPages = null;
        UnreadablePages = null;
        OcrFailureKind = null;
        OcrAverageConfidence = null;
        LowConfidenceLines = 0;
        LowConfidencePages = null;
        DegradedReasons = null;
        // 校对冗余列随代次失效；显式保留校对（默认）时维持原值，待索引完成后按源文件哈希合并。
        if (!keepProofread)
        {
            ResetProofreadState(nowUtc);
        }
    }

    /// <summary>草稿保存/丢弃后重算生效状态；未知状态直接拒绝。</summary>
    public void SetProofreadStatus(string status, DateTime nowUtc)
    {
        if (!AiKnowledgeProofreadStatus.IsValid(status))
        {
            throw new DomainException($"未知的人工校对状态：{status}");
        }
        ProofreadStatus = status;
        UpdateTime = nowUtc;
    }

    /// <summary>接受校对发布：进入待同步态并把生效状态推进为 active/none。</summary>
    public void AcceptProofreadPublish(bool isActive, DateTime nowUtc)
    {
        RequestProofreadSync(nowUtc);
        ProofreadStatus = isActive ? AiKnowledgeProofreadStatus.Active : AiKnowledgeProofreadStatus.None;
    }

    /// <summary>请求发布校对更新：仅已就绪文档可进入待同步态。</summary>
    public void RequestProofreadSync(DateTime nowUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Ready)
        {
            throw new DomainException("只有已就绪的文档可以发布 OCR 校对更新");
        }
        ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Pending;
        ProofreadSyncError = null;
        UpdateTime = nowUtc;
    }

    /// <summary>外部向量发件箱已写好：从待发布或处理中转入同步中。</summary>
    public void MarkProofreadSyncing(DateTime nowUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Ready)
        {
            throw new DomainException("只有已就绪的文档可以发布 OCR 校对更新");
        }
        if (ProofreadSyncStatus is not (AiKnowledgeProofreadSyncStatus.Pending
            or AiKnowledgeProofreadSyncStatus.Processing))
        {
            throw new DomainException("当前没有待同步的 OCR 校对更新");
        }
        ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Syncing;
        ProofreadSyncError = null;
        UpdateTime = nowUtc;
    }

    /// <summary>
    /// 校对结果切换生效：原子更新目标代次与校对标记，主索引状态保持不变。
    /// </summary>
    public void CompleteProofreadSync(bool isActive, string? payloadHash, string? statusAfter,
        string? digest, long publishedTargetId, int generation, int chunkCount, DateTime nowUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Ready || publishedTargetId <= 0)
        {
            throw new DomainException("只有已就绪的文档可以收口 OCR 校对更新");
        }
        PublishedTargetId = publishedTargetId;
        IndexGeneration = generation;
        ChunkCount = chunkCount;
        IndexedAt = nowUtc;
        IndexDigest = NormalizeDigest(digest);
        ProofreadAppliedHash = isActive ? NormalizeDigest(payloadHash) : null;
        ProofreadStatus = statusAfter ?? (isActive ? AiKnowledgeProofreadStatus.Active : AiKnowledgeProofreadStatus.None);
        ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Idle;
        ProofreadSyncError = null;
        UpdateTime = nowUtc;
    }

    /// <summary>校对发布失败：只写校对同步态与错误，绝不改动主索引状态与目标。</summary>
    public void FailProofreadSync(string errorMessage, DateTime nowUtc)
    {
        if (Status != AiKnowledgeDocumentStatus.Ready)
        {
            return;
        }
        ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Failed;
        ProofreadSyncError = errorMessage.Length > MaxErrorLength
            ? errorMessage[..MaxErrorLength]
            : errorMessage;
        UpdateTime = nowUtc;
    }

    /// <summary>重置校对同步态与冗余标记，供普通重跑或放弃校对时收口。</summary>
    public void ResetProofreadState(DateTime nowUtc)
    {
        ProofreadStatus = AiKnowledgeProofreadStatus.None;
        ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Idle;
        ProofreadSyncError = null;
        ProofreadAppliedHash = null;
        UpdateTime = nowUtc;
    }

    /// <summary>把抽取诊断写入文档行的 OCR 相关字段。</summary>
    private void ApplyDiagnostics(AiKnowledgeExtractionDiagnostics? diagnostics)
    {
        OcrApplied = diagnostics?.OcrApplied == true;
        OcrPages = NormalizePageList(diagnostics?.OcrPages);
        UnreadablePages = NormalizePageList(diagnostics?.UnreadablePages);
        OcrFailureKind = diagnostics is null || diagnostics.OcrFailureKind == DocumentOcrFailureKind.None
            ? null
            : diagnostics.OcrFailureKind.ToString();
        OcrAverageConfidence = diagnostics?.OcrAverageConfidence;
        LowConfidenceLines = diagnostics?.LowConfidenceLines ?? 0;
        LowConfidencePages = NormalizePageList(diagnostics?.LowConfidencePages);
        DegradedReasons = NormalizeDegradedReasons(diagnostics?.DegradedReasons);
    }

    /// <summary>规范化页号清单并按列宽截断；空白输入返回 <c>null</c>。</summary>
    private static string? NormalizePageList(string? pages)
    {
        if (string.IsNullOrWhiteSpace(pages))
        {
            return null;
        }
        var trimmed = pages.Trim();
        return trimmed.Length <= MaxPageListLength ? trimmed : trimmed[..MaxPageListLength];
    }

    /// <summary>规范化降级原因汇总并按列宽截断；空白输入返回 <c>null</c>。</summary>
    private static string? NormalizeDegradedReasons(string? reasons)
    {
        if (string.IsNullOrWhiteSpace(reasons))
        {
            return null;
        }
        var trimmed = reasons.Trim();
        return trimmed.Length <= MaxDegradedReasonsLength ? trimmed : trimmed[..MaxDegradedReasonsLength];
    }

    /// <summary>
    /// 追加一条索引期降级注记（如解析档位回落、切块策略降级）。与解析诊断共用同一字段与列宽，
    /// 保证治理端只需读 <see cref="DegradedReasons"/> 即可看到全部降级信息。
    /// </summary>
    public void AppendDegradedReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return;
        }
        DegradedReasons = NormalizeDegradedReasons(
            DegradedReasons is null ? reason.Trim() : $"{DegradedReasons};{reason.Trim()}");
    }

    /// <summary>
    /// 提交人工切块边界（字符区间 JSON）；<c>null</c>/空串表示清除。
    /// 结构合法性由 <c>AiKnowledgeManualChunkBoundaries.Parse</c> 校验，坐标契约在索引期结合全文复验。
    /// </summary>
    public void ReplaceManualBoundaries(string? manualBoundariesJson)
    {
        if (string.IsNullOrWhiteSpace(manualBoundariesJson))
        {
            ManualBoundariesJson = null;
            return;
        }
        var trimmed = manualBoundariesJson.Trim();
        ManualBoundariesJson = trimmed.Length <= MaxManualBoundariesLength
            ? trimmed
            : trimmed[..MaxManualBoundariesLength];
    }

    /// <summary>复用 schema 的规范化口径处理文档元数据。</summary>
    private static string? NormalizeMetaFields(string? metaFieldsJson)
        => AiKnowledgeMetadataSchema.NormalizeMetaFields(metaFieldsJson);

    /// <summary>去掉摘要首尾空白；空白输入返回 <c>null</c>。</summary>
    private static string? NormalizeDigest(string? digest)
        => string.IsNullOrWhiteSpace(digest) ? null : digest.Trim();

    /// <summary>规范化媒体元数据 JSON 并按列宽截断；空白输入返回 <c>null</c>。</summary>
    private static string? NormalizeMediaMeta(string? mediaMetaJson)
    {
        if (string.IsNullOrWhiteSpace(mediaMetaJson))
        {
            return null;
        }
        var trimmed = mediaMetaJson.Trim();
        return trimmed.Length <= MaxMediaMetaLength ? trimmed : trimmed[..MaxMediaMetaLength];
    }

    /// <summary>去掉注记首尾空白并按列宽截断；空白输入返回 <c>null</c>。</summary>
    private static string? NormalizeNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return null;
        }
        var trimmed = note.Trim();
        return trimmed.Length <= MaxEnhanceNoteLength ? trimmed : trimmed[..MaxEnhanceNoteLength];
    }
}

/// <summary>
/// 索引阶段与进度口径：只在文档行上做展示型记录，不参与状态机判定；
/// 阶段权重来自 <c>Ai:Rag:IndexProgress*Weight</c>（代码默认值，不写配置文件）。
/// </summary>
public static class AiKnowledgeIndexProgress
{
    /// <summary>空闲阶段。</summary>
    public const int StageIdle = 0;

    /// <summary>解析阶段。</summary>
    public const int StageParsing = 1;

    /// <summary>分块阶段。</summary>
    public const int StageChunking = 2;

    /// <summary>向量化阶段。</summary>
    public const int StageEmbedding = 3;

    /// <summary>向量同步阶段。</summary>
    public const int StageSyncing = 4;

    /// <summary>完成阶段。</summary>
    public const int StageCompleted = 5;

    /// <summary>失败阶段。</summary>
    public const int StageFailed = -1;

    /// <summary>各阶段结束时的百分比；<see cref="SyncStart"/> 即外部向量同步的起点。</summary>
    public readonly record struct Plan(int ParseEnd, int ChunkEnd, int EmbedEnd)
    {
        /// <summary>外部向量同步的起始百分比。</summary>
        public int SyncStart => EmbedEnd;
    }

    /// <summary>按权重折算各阶段结束百分比；权重全为 0 时回退默认分配。</summary>
    public static Plan CreatePlan(int parseWeight, int chunkWeight, int embedWeight, int syncWeight)
    {
        var weights = new[]
        {
            Math.Max(0, parseWeight),
            Math.Max(0, chunkWeight),
            Math.Max(0, embedWeight),
            Math.Max(0, syncWeight)
        };
        var total = weights.Sum();
        if (total == 0)
        {
            weights = [15, 25, 55, 5];
            total = 100;
        }

        int Scale(int weight) => (int)Math.Round(weight * 100d / total, MidpointRounding.AwayFromZero);
        var parseEnd = Math.Clamp(Scale(weights[0]), 0, 100);
        var chunkEnd = Math.Clamp(parseEnd + Scale(weights[1]), 0, 100);
        var embedEnd = Math.Clamp(chunkEnd + Scale(weights[2]), 0, 100);
        return new Plan(parseEnd, chunkEnd, embedEnd);
    }
}

/// <summary>
/// 知识文档解析档位：<see cref="Basic"/> 跟随全局 OCR 预算；<see cref="Enhanced"/> 用更高 DPI、更多页数与更长时长；
/// <see cref="Vision"/> 在增强档基础上把仍不可读的页交给视觉模型转录。
/// <para>
/// 默认 <see cref="Enhanced"/>：知识库的价值在于可检索内容，扫描件缺页造成的召回缺失比多花 OCR 预算代价更高。
/// </para>
/// </summary>
public static class AiKnowledgeOcrMode
{
    /// <summary>基础档：文字层 + 全局配置的 OCR 页数/时长预算。</summary>
    public const string Basic = "Basic";

    /// <summary>增强档：更高渲染 DPI、更多 OCR 页数与更长时长预算。</summary>
    public const string Enhanced = "Enhanced";

    /// <summary>视觉档：增强档预算 + 不可读页经视觉模型转录（受部署开关与页数/时长预算约束）。</summary>
    public const string Vision = "Vision";

    /// <summary>默认档位（库级默认与文档级缺省均取此值）。</summary>
    public const string Default = Enhanced;

    /// <summary>判断是否为已知解析档位（大小写不敏感）。</summary>
    public static bool IsValid(string? mode)
        => string.Equals(mode, Basic, StringComparison.OrdinalIgnoreCase)
           || string.Equals(mode, Enhanced, StringComparison.OrdinalIgnoreCase)
           || string.Equals(mode, Vision, StringComparison.OrdinalIgnoreCase);

    /// <summary>把档位归一到规范写法；未知值回退到默认档位。</summary>
    public static string Normalize(string? mode)
    {
        if (string.Equals(mode, Basic, StringComparison.OrdinalIgnoreCase))
        {
            return Basic;
        }
        return string.Equals(mode, Vision, StringComparison.OrdinalIgnoreCase) ? Vision : Default;
    }

    /// <summary>视觉转录档位（增强预算 + 不可读页视觉补录）。</summary>
    public static bool IsVision(string? mode) => string.Equals(mode, Vision, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 索引抽取诊断：把 OCR 覆盖页与不可读页随完成命令落到文档行，
/// 治理端据此展示「OCR ×N」徽标与不可读页提示。
/// </summary>
/// <param name="OcrApplied">本次是否由 OCR 产出文本。</param>
/// <param name="OcrPages">OCR 产出文本的页号清单。</param>
/// <param name="UnreadablePages">未能识别文字的页号清单。</param>
/// <param name="OcrFailureKind">最近一次 OCR/解析失败分类。</param>
/// <param name="OcrAverageConfidence">OCR 平均置信度。</param>
/// <param name="LowConfidenceLines">低于阈值的识别行数。</param>
/// <param name="LowConfidencePages">低置信页码清单。</param>
/// <param name="DegradedReasons">降级原因汇总。</param>
[NonPersistentDomainType]
public sealed record AiKnowledgeExtractionDiagnostics(
    bool OcrApplied,
    string? OcrPages = null,
    string? UnreadablePages = null,
    DocumentOcrFailureKind OcrFailureKind = DocumentOcrFailureKind.None,
    double? OcrAverageConfidence = null,
    int LowConfidenceLines = 0,
    string? LowConfidencePages = null,
    string? DegradedReasons = null)
{
    /// <summary>由 OCR 页号清单与流水线诊断构造抽取诊断。</summary>
    public static AiKnowledgeExtractionDiagnostics FromPages(IReadOnlyList<int> ocrPages,
        IReadOnlyList<int> unreadablePages, DocumentOcrFailureKind ocrFailureKind =
            DocumentOcrFailureKind.None, DocumentExtractionDiagnostics? pipeline = null)
        => new(ocrPages.Count > 0, Join(ocrPages), Join(unreadablePages), ocrFailureKind,
            pipeline?.OcrAverageConfidence, pipeline?.LowConfidenceLines ?? 0,
            Join(pipeline?.LowConfidencePages),
            pipeline?.DegradedReasons is { Count: > 0 } reasons ? string.Join(';', reasons) : null);

    /// <summary>从已落库的文档行还原抽取诊断。</summary>
    public static AiKnowledgeExtractionDiagnostics FromDocument(AiKnowledgeDocument document)
        => new(document.OcrApplied, document.OcrPages, document.UnreadablePages,
            ParseFailureKind(document.OcrFailureKind), document.OcrAverageConfidence, document.LowConfidenceLines,
            document.LowConfidencePages, document.DegradedReasons);

    /// <summary>解析失败分类字符串；非法值按 <c>None</c> 处理。</summary>
    private static DocumentOcrFailureKind ParseFailureKind(string? value)
        => value is not null && Enum.TryParse<DocumentOcrFailureKind>(value, out var parsed) ? parsed
            : DocumentOcrFailureKind.None;

    /// <summary>页号去重升序后拼成逗号分隔清单；空清单返回 <c>null</c>。</summary>
    private static string? Join(IReadOnlyList<int>? pages)
        => pages is not { Count: > 0 } ? null : string.Join(',', pages.Distinct().Order());
}
