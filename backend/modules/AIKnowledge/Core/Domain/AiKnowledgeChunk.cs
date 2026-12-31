using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>知识分段实体：承载喂养文本、向量及其在源文档中的位置与检索增强字段。</summary>
public sealed class AiKnowledgeChunk : AuditableEntity
{
    /// <summary>
    /// 前缀列宽。面包屑链 + 重叠片段在极端文档下可能超过 512，
    /// 而截断会破坏"Content == PrefixText + 正文区间"的不变量，故放宽到 1024。
    /// </summary>
    public const int MaxPrefixLength = 1024;

    /// <summary>关键词列宽（英文逗号分隔）；与 <c>ai_knowledge_chunk.keywords</c> 对齐。</summary>
    public const int MaxKeywordsLength = 512;

    /// <summary>问题列上限（每行一条）；仅防御异常输出，正常由增强器按条数截断。</summary>
    public const int MaxQuestionsLength = 4_000;

    /// <summary>父块键列宽（SHA-256 截断 16 位十六进制，含前缀余量）。</summary>
    public const int MaxParentKeyLength = 32;

    /// <summary>
    /// 语义来源列宽；仅诊断用（区分“区域视觉描述占位块”等机器语义来源）。
    /// <para>必须不短于 <see cref="SemanticSourceRegionDescription"/>：否则落库时被静默截断，
    /// 常量比较与排障都会拿到半个标记。</para>
    /// </summary>
    public const int MaxSemanticSourceLength = 32;

    /// <summary>区域语义描述列宽：模型输出上限 384 token，两行中文足够，留足余量。</summary>
    public const int MaxSemanticDescriptionLength = 2_048;

    /// <summary>块级摘要列宽（一句话概述）；与 <c>ai_knowledge_chunk.summary</c> 对齐。</summary>
    public const int MaxSummaryLength = 512;

    /// <summary>媒体引用 JSON 列宽；与 <c>ai_knowledge_chunk.media_refs_json</c> 对齐。</summary>
    public const int MaxMediaRefsLength = 8_000;

    /// <summary>切块来源列宽；与 <c>ai_knowledge_chunk.source_kind</c> 对齐。</summary>
    public const int MaxSourceKindLength = 16;

    /// <summary>切块来源：自动策略（含模板类切块管线折算出的自动块）。</summary>
    public const string SourceKindAuto = "auto";

    /// <summary>切块来源：人工边界（manual 预设）。</summary>
    public const string SourceKindManual = "manual";

    /// <summary>切块来源：DSL 管线。</summary>
    public const string SourceKindDsl = "dsl";

    /// <summary>语义来源：区域视觉描述（纯图形/空表/印章区域的占位块）。</summary>
    public const string SemanticSourceRegionDescription = "region_description";

    /// <summary>分段主键。</summary>
    public long Id { get; set; }

    /// <summary>所属文档主键。</summary>
    public long DocumentId { get; set; }

    /// <summary>所属知识库主键。</summary>
    public long KnowledgeId { get; set; }

    /// <summary>分段序号（从 1 开始）。</summary>
    public int ChunkNo { get; set; }

    /// <summary>索引代次。</summary>
    public int IndexGeneration { get; set; } = 1;

    /// <summary>发布到的向量目标主键；未发布为 <c>null</c>。</summary>
    public long? VectorTargetId { get; set; }

    /// <summary>完整喂养文本（= <see cref="PrefixText"/> + 正文区间切片），embedding 与上下文都用它。</summary>
    public string Content { get; set; } = "";

    /// <summary>前缀原文（标题面包屑 / 重叠片段）；为空表示 <see cref="Content"/> 就是正文本身。</summary>
    public string PrefixText { get; set; } = "";

    /// <summary>喂养文本的令牌数。</summary>
    public int TokenCount { get; set; }

    /// <summary>向量字节序列（按 float 切分）。</summary>
    public byte[] Vector { get; set; } = [];

    /// <summary>
    /// 向量状态：见 <see cref="AiKnowledgeChunkVectorStatus"/>。缺向量块保留正文照常参与关键词通道与编译旁路，
    /// 状态必须显式落库，禁止用"空字节"反推。
    /// </summary>
    public string VectorStatus { get; set; } = AiKnowledgeChunkVectorStatus.Embedded;

    /// <summary>缺向量原因码（闭合集合，见 <see cref="AiKnowledgeVectorReasonCodes"/>）；有效向量为 null。</summary>
    public string? VectorReasonCode { get; set; }

    /// <summary>向量维度（等于字节数 / 4）；无有效向量为 0。</summary>
    public int VectorDimension { get; set; }

    /// <summary>块在源文本中的起始字符偏移（含）；结构化分块同样回链全文坐标。</summary>
    public int StartPosition { get; set; }

    /// <summary>块在源文本中的结束字符偏移（不含）。</summary>
    public int EndPosition { get; set; }

    /// <summary>所属标题（结构化解析前为空）。</summary>
    public string? Heading { get; set; }

    /// <summary>
    /// 所属标题层级（1 起，对齐抽取契约 <c>DocumentSection.HeadingLevel</c>）；
    /// 编译期结构树据此还原“章—节—小节”层级，无层级信息时为空。
    /// </summary>
    public int? HeadingLevel { get; set; }

    /// <summary>所属页码（分页格式；无分页概念时为空）。</summary>
    public int? Page { get; set; }

    /// <summary>块起始字符的页内纵坐标（pt，左上原点 y 向下）；缺失时为空。</summary>
    public double? Top { get; set; }

    /// <summary>块起始字符的页内横坐标（pt）；缺失时为空。</summary>
    public double? Left { get; set; }

    /// <summary>
    /// 父块键：父子分块下同一父块的子行共享该值，用于按 <c>(parent_key, document_id)</c> 提升父行；
    /// 父行自身也带同一个键，非父子模式为 null。
    /// </summary>
    public string? ParentKey { get; set; }

    /// <summary>
    /// 是否参与召回。父行为 false（隐藏行，只用于提供更大上下文），子行与普通分块为 true。
    /// </summary>
    public bool IsVisible { get; set; } = true;

    /// <summary>索引期 LLM 抽取的关键词（英文逗号分隔）；只进关键词召回通道，不进向量与正文。</summary>
    public string? Keywords { get; set; }

    /// <summary>索引期 LLM 生成的可能问题（每行一条）；只进关键词召回通道，不进向量与正文。</summary>
    public string? Questions { get; set; }

    /// <summary>
    /// 语义来源标记（仅诊断用）：正文为空、靠区域视觉描述才成立的占位块标记为
    /// <see cref="SemanticSourceRegionDescription"/>；普通块为空。
    /// </summary>
    public string? SemanticSource { get; set; }

    /// <summary>
    /// 区域视觉描述原文（机器生成）：仅供分段查看等诊断场景展示，
    /// <b>不参与坐标契约、不作为可引用正文</b>（docs/需求说明-06-AI知识库.md）。
    /// </summary>
    public string? SemanticDescription { get; set; }

    /// <summary>
    /// 块级摘要（索引期 LLM 产出）：进向量拼接与关键词通道，<b>不作为可引用正文</b>。
    /// </summary>
    public string? Summary { get; set; }

    /// <summary>
    /// 切块来源：<see cref="SourceKindAuto"/> / <see cref="SourceKindManual"/> / <see cref="SourceKindDsl"/>；
    /// 仅用于溯源与治理展示，不参与坐标契约。
    /// </summary>
    public string SourceKind { get; set; } = SourceKindAuto;

    /// <summary>管线版本主键：模板/DSL 切块管线均写入；未绑定管线为 <c>null</c>。</summary>
    public long? PipelineVersionId { get; set; }

    /// <summary>块内容类别：<see cref="ChunkContentKind"/> 闭合值，与 <see cref="SourceKind"/> 正交。</summary>
    public string ContentKind { get; set; } = ChunkContentKind.Text;

    /// <summary>
    /// 块级媒体引用 JSON（图片 UTF-16 偏移锚点 + OSS 缩略图键）；无媒体或未启用时为 <c>null</c>。
    /// <para>媒体描述只参与关键词通道，不作为可引用正文。</para>
    /// </summary>
    public string? MediaRefsJson { get; set; }

    /// <summary>
    /// embedding 输入快照 JSON（FR-KB-02）：记录产生本块向量时的
    /// title / fields / title_weight / tokenizer_asset_id / embedding_model_key / dimension；
    /// 用于换模型或改权重后精确判定需要重算的块。无向量（隐藏父行）时为 <c>null</c>。
    /// </summary>
    public string? EmbeddingInputJson { get; set; }

    /// <summary>并发版本号。</summary>
    public int? Version { get; set; } = 1;

    /// <summary>新建分段并校验标识、正文、向量与位置区间，超长文本字段按列宽截断。</summary>
    public static AiKnowledgeChunk Create(long documentId, long knowledgeId, int chunkNo,
        string content, int tokenCount, byte[] vector, int indexGeneration = 1, long? vectorTargetId = null,
        int startPosition = 0, int endPosition = 0, string? heading = null, int? headingLevel = null,
        int? page = null,
        double? top = null, double? left = null,
        string? parentKey = null, bool isVisible = true, string prefixText = "", string? keywords = null,
        string? questions = null, string? semanticSource = null, string? semanticDescription = null,
        string? summary = null, string? sourceKind = null, long? pipelineVersionId = null,
        string? mediaRefsJson = null, string? embeddingInputJson = null,
        string? vectorStatus = null, string? vectorReasonCode = null, int vectorDimension = 0,
        string? contentKind = null)
    {
        if (documentId <= 0 || knowledgeId <= 0 || chunkNo < 1 || indexGeneration < 1)
        {
            throw new DomainException("知识分段标识无效");
        }
        if (string.IsNullOrWhiteSpace(content))
        {
            // 纯图形/空表区域正文为空，语义只能靠关键词或摘要承载。
            // 放宽条件必须要求二者至少一个非空，否则“空正文块”会成为无法解释、也无法被引用核查的脏数据。
            if (string.IsNullOrWhiteSpace(keywords) && string.IsNullOrWhiteSpace(summary))
            {
                throw new DomainException("知识分段正文为空且没有可索引的关键词或摘要");
            }
            // 空正文块的来源必须显式标记，否则排障时无法区分“正常文本块”与“纯语义占位块”。
            if (string.IsNullOrWhiteSpace(semanticSource))
            {
                throw new DomainException("正文为空的分段必须标记语义来源（semanticSource）");
            }
        }
        if (tokenCount < 0 || vector.Length % sizeof(float) != 0)
        {
            throw new DomainException("知识分段令牌数或向量无效");
        }

        var dimension = vector.Length == 0 ? 0 : vector.Length / sizeof(float);
        if (vectorDimension != 0 && vectorDimension != dimension)
        {
            throw new DomainException("知识分段向量维度与向量字节数不一致");
        }

        // 隐藏父行不参与召回与向量同步，状态固定为不适用；可见块允许缺向量（预算/超窗降级），
        // 但必须显式标记缺向量状态与原因码，禁止用空字节反推状态。
        var resolvedStatus = ResolveVectorStatus(isVisible, vector.Length > 0, vectorStatus);
        if (startPosition < 0 || endPosition < startPosition)
        {
            throw new DomainException("知识分段位置区间无效");
        }
        return new AiKnowledgeChunk
        {
            DocumentId = documentId,
            KnowledgeId = knowledgeId,
            ChunkNo = chunkNo,
            IndexGeneration = indexGeneration,
            VectorTargetId = vectorTargetId,
            Content = content,
            PrefixText = prefixText ?? "",
            TokenCount = tokenCount,
            Vector = vector,
            VectorStatus = resolvedStatus,
            VectorReasonCode = vector.Length == 0
                ? Truncate(vectorReasonCode, AiKnowledgeVectorReasonCodes.MaxLength)
                : null,
            VectorDimension = dimension,
            ContentKind = ResolveContentKind(isVisible, contentKind),
            StartPosition = startPosition,
            EndPosition = endPosition,
            Heading = heading,
            HeadingLevel = headingLevel is > 0 ? headingLevel : null,
            Page = page,
            Top = top,
            Left = left,
            ParentKey = parentKey,
            IsVisible = isVisible,
            Keywords = Truncate(keywords, MaxKeywordsLength),
            Questions = Truncate(questions, MaxQuestionsLength),
            SemanticSource = Truncate(semanticSource, MaxSemanticSourceLength),
            SemanticDescription = Truncate(semanticDescription, MaxSemanticDescriptionLength),
            Summary = Truncate(summary, MaxSummaryLength),
            SourceKind = NormalizeSourceKind(sourceKind),
            PipelineVersionId = pipelineVersionId,
            MediaRefsJson = Truncate(mediaRefsJson, MaxMediaRefsLength),
            // JSON 载荷不截断：切断会产出无法解析的半截 JSON，重建判据反而失真。
            EmbeddingInputJson = string.IsNullOrWhiteSpace(embeddingInputJson) ? null : embeddingInputJson.Trim(),
            Version = 1
        };
    }

    /// <summary>把切块来源归一到已知取值；空白或未知值按自动策略处理。</summary>
    private static string NormalizeSourceKind(string? sourceKind)
        => sourceKind switch
        {
            SourceKindManual => SourceKindManual,
            SourceKindDsl => SourceKindDsl,
            _ => SourceKindAuto
        };

    /// <summary>
    /// 归一向量状态：隐藏父行固定为不适用；可见块有向量时只接受有效状态（缺省补 embedded），
    /// 无向量时必须显式标记预算/窗口类原因状态，避免落库出现"空向量 + embedded"的脏数据。
    /// </summary>
    private static string ResolveVectorStatus(bool isVisible, bool hasVector, string? vectorStatus)
    {
        if (!isVisible)
        {
            return AiKnowledgeChunkVectorStatus.NotApplicableHidden;
        }

        if (hasVector)
        {
            if (vectorStatus is not null && !AiKnowledgeChunkVectorStatus.IsValid(vectorStatus))
            {
                throw new DomainException("带向量的分段不能标记为缺向量状态");
            }

            return string.IsNullOrWhiteSpace(vectorStatus)
                ? AiKnowledgeChunkVectorStatus.Embedded
                : vectorStatus;
        }

        return vectorStatus switch
        {
            AiKnowledgeChunkVectorStatus.SkippedBlocksBudget
                or AiKnowledgeChunkVectorStatus.SkippedDurationBudget
                or AiKnowledgeChunkVectorStatus.FailedWindow => vectorStatus!,
            _ => throw new DomainException("缺向量分段必须显式标记缺向量状态与原因码")
        };
    }

    /// <summary>归一内容类别：隐藏父行固定为 hidden_parent；可见块缺省为 text，未知取值直接拒绘。</summary>
    private static string ResolveContentKind(bool isVisible, string? contentKind)
    {
        if (!isVisible)
        {
            return ChunkContentKind.HiddenParent;
        }

        return string.IsNullOrWhiteSpace(contentKind)
            ? ChunkContentKind.Text
            : contentKind.Trim() is { Length: > 0 } trimmed && ChunkContentKind.IsValid(trimmed)
                ? trimmed
                : throw new DomainException($"未知的分段内容类别：{contentKind}");
    }

    /// <summary>去掉首尾空白并按列宽截断；空白输入返回 <c>null</c>。</summary>
    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
