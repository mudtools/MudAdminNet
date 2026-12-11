using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// AI 配置（<b>仅部署层</b>，docs/需求说明-05-AI.md）：
/// 模型与 MCP 服务清单分别保存在 <c>sys_ai_model</c>、<c>sys_ai_mcp_server</c> 表中由管理端维护，
/// 编排（提示词/工具/采样参数）来自智能体发布快照；本类只保留"改文件 + 重启"才该变的部署层开关与护栏。
/// </summary>
public sealed class AiOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Ai";

    /// <summary>单次请求超时的最小允许值（秒）：模型级超时不得低于它</summary>
    public const int MinTimeoutSeconds = 5;

    /// <summary>总开关/紧急熔断：与"存在启用模型"取 AND，关闭后对话直接拒绝</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// 全局兜底指令：仅当智能体发布快照的冻结提示词与模型级 <c>system_prompt</c> 都为空时生效。
    /// 常规对话的指令来自智能体绑定的提示词资产，不由此键决定。
    /// </summary>
    public string? SystemPrompt { get; set; }

    /// <summary>全局超时上限（秒）：模型级 <c>timeout_seconds</c> 取 min</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>单次请求的最大入站消息条数（超过直接拒绝；服务端历史不占用该额度）</summary>
    public int MaxMessages { get; set; } = 20;

    /// <summary>
    /// 会话活跃窗口（分钟）：超过该时长未续聊则重置上下文（历史仍保留，仅不再送入模型）。
    /// 会话与轮次已入库，<b>不再</b>是 Redis 快照 TTL。
    /// </summary>
    public int SessionTtlMinutes { get; set; } = 120;

    /// <summary>附件能力（配置节 <c>Ai:Attachment</c>；关闭后对话页不显示上传入口）</summary>
    public AiAttachmentOptions Attachment { get; set; } = new();

    /// <summary>知识索引与召回护栏</summary>
    public AiRagOptions Rag { get; set; } = new();

    /// <summary>部署级向量存储提供程序</summary>
    public AiVectorStoreOptions VectorStore { get; set; } = new();

    /// <summary>长期记忆（部署开关 + 召回护栏）</summary>
    public AiMemoryOptions Memory { get; set; } = new();

    /// <summary>思考过程与推理档位</summary>
    public AiReasoningOptions Reasoning { get; set; } = new();

    /// <summary>推荐问题</summary>
    public AiRecommendationOptions Recommendation { get; set; } = new();

    /// <summary>远程文件解析</summary>
    public AiRemoteFileOptions RemoteFile { get; set; } = new();

    /// <summary>MCP 客户端传输</summary>
    public AiMcpOptions Mcp { get; set; } = new();

    /// <summary>工具运行时护栏（内部调优，不落配置文件）</summary>
    public AiToolRuntimeOptions Tools { get; set; } = new();

    /// <summary>文件型技能包（配置节 <c>Ai:Skill</c>；须登记 config.manifest.json）</summary>
    public AiSkillOptions Skill { get; set; } = new();

    /// <summary>系统文档只读工具（部署键只保留 Ai:DocumentTools:Enabled）</summary>
    public AiDocumentToolOptions DocumentTools { get; set; } = new();

    /// <summary>平台槽位提示词（部署键只保留 Ai:PromptSlots:Enabled 熔断开关）</summary>
    public AiPromptSlotOptions PromptSlots { get; set; } = new();
}

/// <summary>
/// 平台槽位提示词配置（<c>Ai:PromptSlots</c>，docs/PRD/PRD-12-提示词中心能力完善-v1.0.md §5.1.2）：
/// 槽位正文本身是提示词资产（保存即生效），本类只保留"一键回退内置常量"的部署级熔断。
/// </summary>
public sealed class AiPromptSlotOptions
{
    /// <summary>
    /// 槽位资产总开关：置 <c>false</c> 后所有槽位立即回退内置指令（应对"坏提示词扩散"）。
    /// 与资产是否存在无关，默认开启。
    /// </summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// 工具运行时护栏（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.1）：
/// 超时、单轮调用次数、单轮结果字符预算与单条结果硬上限。
/// <para>
/// 这些是内部调优项，不落配置文件；需要偏离默认值时由部署注入 <c>Ai__Tools__*</c> 环境变量。
/// </para>
/// </summary>
public sealed class AiToolRuntimeOptions
{
    /// <summary>单次工具调用超时（秒）；超时返回可读错误，不中断整轮对话</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>单轮工具调用次数上限（所有业务/MCP 工具共用）</summary>
    public int MaxCallsPerTurn { get; set; } = 8;

    /// <summary>
    /// 单轮挂载工具数量上限（内置 → 业务 → 技能 → MCP 顺序裁剪，超出记 Warning）。
    /// <para>纯内部调优：不落配置文件、不登记 manifest，由 <c>Ai__Tools__MaxToolsPerTurn</c> 注入。</para>
    /// </summary>
    public int MaxToolsPerTurn { get; set; } = 20;

    /// <summary>单轮工具结果字符总预算</summary>
    public int MaxTotalResultChars { get; set; } = 48_000;

    /// <summary>单条结果字符硬上限；必须 ≤ <see cref="MaxTotalResultChars"/></summary>
    public int HardResultCharsCap { get; set; } = 24_000;
}

/// <summary>
/// 文件型技能包护栏（<c>Ai:Skill</c>）：只允许"提示词指令包 + 只读资源注入"，
/// 不支持任意脚本执行；大小/条目/扩展名在服务上传入口强制校验。
/// </summary>
public sealed class AiSkillOptions
{
    /// <summary>技能包管理面写操作（上传/启停/删除）总开关；关闭后命令层统一拦截</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>已删除技能包的 OSS 字节保留天数（回收 Job 宽限期；≤0 视为禁用自动清理）</summary>
    public int RecycleGraceDays { get; set; } = 7;

    /// <summary>ZIP 包字节上限（默认 2MB）</summary>
    public int MaxPackageBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>单文件字节上限（默认 500KB）</summary>
    public int MaxEntryBytes { get; set; } = 500 * 1024;

    /// <summary>ZIP 条目数上限（默认 50）</summary>
    public int MaxEntries { get; set; } = 50;

    /// <summary>ZIP 解压后累计字节上限（防压缩炸弹；默认 20MB；≤0 表示不限制）</summary>
    public long MaxTotalUncompressedBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>允许的扩展名白名单（小写，含点；默认 .md/.txt/.json/.csv/.yaml）</summary>
    public IReadOnlyList<string> AllowedExtensions { get; set; } =
        [".md", ".txt", ".json", ".csv", ".yaml"];

    /// <summary>技能正文注入单次工具结果上限（字符，默认 8k；SKILL.md 自身上限 20k 由领域层校验）</summary>
    public int MaxInjectChars { get; set; } = 8_000;
}

/// <summary>
/// 系统文档只读工具护栏（<c>Ai:DocumentTools</c>）。
/// 文档工具是唯一“整篇搬运”风险点，故读取次数与字符预算独立计价，不与通用工具预算混算。
/// </summary>
public sealed class AiDocumentToolOptions
{
    /// <summary>文档工具总开关；关闭后工具从目录与授权页消失</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>单次检索返回条数（1–20）</summary>
    public int MaxSearchResults { get; set; } = 10;

    /// <summary>单次读取返回字符上限</summary>
    public int MaxReadChars { get; set; } = 8_000;

    /// <summary>单次解析字符上限（超过只返回前 N 字符并标记解析截断）</summary>
    public int MaxParseChars { get; set; } = 60_000;

    /// <summary>PDF/PPT 页数上限</summary>
    public int MaxPdfPages { get; set; } = 30;

    /// <summary>工具链路 OCR 页数上限：整条调用受 30s 硬超时约束，预算必须更紧</summary>
    public int PdfOcrMaxPages { get; set; } = 10;

    /// <summary>工具链路 OCR 时长预算（秒）</summary>
    public int PdfOcrBudgetSeconds { get; set; } = 10;

    /// <summary>单文件字节上限</summary>
    public int MaxBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>单轮最多读取次数</summary>
    public int MaxReadsPerTurn { get; set; } = 4;

    /// <summary>单轮读取字符总预算</summary>
    public int MaxReadCharsPerTurn { get; set; } = 32_000;

    /// <summary>文档工具独立超时（秒）</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>单份文档提案的正文/载荷字符上限（M4 propose_document）</summary>
    public int MaxProposalChars { get; set; } = 20_000;

    /// <summary>单份 xlsx 提案的工作表数量上限</summary>
    public int MaxProposalSheets { get; set; } = 10;

    /// <summary>单份 xlsx 提案的单个工作表行数上限</summary>
    public int MaxProposalRows { get; set; } = 10_000;

    /// <summary>文档提案有效期（分钟）；超时后确认端点按已过期处理</summary>
    public int ProposalTtlMinutes { get; set; } = 10;
}

/// <summary>长期记忆配置（Ai:Memory）</summary>
public sealed class AiMemoryOptions
{
    /// <summary>记忆总开关（关闭后不召回、不挂载记忆工具；与智能体级开关取 AND）</summary>
    public bool Enabled { get; set; }

    /// <summary>单次召回的最大条数</summary>
    public int MaxRecall { get; set; } = 3;

    /// <summary>
    /// 召回的最低综合分：相关性 × 0.7 + 重要度归一 × 0.3 + 封顶热度项，总分截断到 ≤1
    /// （双通道时相关性为 RRF 归一化分；单通道为余弦/关键词）。默认 0.55。
    /// </summary>
    public double MinScore { get; set; } = 0.55;

    /// <summary>单条记忆正文字符上限</summary>
    public int MaxContentChars { get; set; } = 2_000;

    /// <summary>单用户活跃记忆条数上限（超过后拒绝新增）</summary>
    public int MaxItemsPerUser { get; set; } = 500;

    /// <summary>召回独立超时（毫秒）；超时按"无记忆"继续</summary>
    public int RecallTimeoutMs { get; set; } = 1_500;

    /// <summary>
    /// 向量双通道开关（默认 false）：开启后记忆写库成功即异步同步到单集合
    /// <c>{VectorStore:CollectionPrefix}_memory</c>，召回时关系库关键词通道与向量通道并行 RRF 融合。
    /// </summary>
    public bool VectorEnabled { get; set; }
}

/// <summary>思考过程配置（Ai:Reasoning）</summary>
public sealed class AiReasoningOptions
{
    /// <summary>思考能力总开关</summary>
    public bool Enabled { get; set; }

    /// <summary>是否允许模型/智能体选择 Full 输出（完整思考链）</summary>
    public bool AllowFullOutput { get; set; }

    /// <summary>是否把思考内容落库（sys_ai_chat_turn.reasoning_content）</summary>
    public bool Persist { get; set; }

    /// <summary>落库思考内容的字符上限（超出截断）</summary>
    public int MaxPersistChars { get; set; } = 8_000;
}

/// <summary>推荐问题配置（Ai:Recommendation）</summary>
public sealed class AiRecommendationOptions
{
    /// <summary>推荐问题总开关（与智能体级开关取 AND）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>生成独立超时（毫秒）；超时静默不下发</summary>
    public int TimeoutMs { get; set; } = 2_000;

    /// <summary>最多生成的问题条数</summary>
    public int MaxQuestions { get; set; } = 3;

    /// <summary>单条问题字符上限</summary>
    public int MaxQuestionChars { get; set; } = 30;
}

/// <summary>远程文件解析配置（Ai:RemoteFile）</summary>
public sealed class AiRemoteFileOptions
{
    /// <summary>远程解析工具总开关</summary>
    public bool Enabled { get; set; }

    /// <summary>允许访问的域名白名单（空 = 不启用任何域名）</summary>
    public IReadOnlyList<string> AllowedDomains { get; set; } = [];

    /// <summary>单文件字节上限</summary>
    public int MaxBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>抽取字符上限</summary>
    public int MaxChars { get; set; } = 50_000;

    /// <summary>PDF 页数上限</summary>
    public int MaxPages { get; set; } = 100;

    /// <summary>远程解析 OCR 页数上限</summary>
    public int PdfOcrMaxPages { get; set; } = 10;

    /// <summary>远程解析 OCR 时长预算（秒）</summary>
    public int PdfOcrBudgetSeconds { get; set; } = 10;

    /// <summary>下载+抽取的独立超时（秒）</summary>
    public int TimeoutSeconds { get; set; } = 30;
}

/// <summary>MCP 客户端配置（Ai:Mcp）</summary>
public sealed class AiMcpOptions
{
    /// <summary>stdio 传输配置</summary>
    public AiMcpStdioOptions Stdio { get; set; } = new();
}

/// <summary>MCP stdio 传输安全边界</summary>
public sealed class AiMcpStdioOptions
{
    /// <summary>stdio 传输总开关</summary>
    public bool Enabled { get; set; }

    /// <summary>允许启动的命令白名单（空 = 不允许任何命令）</summary>
    public IReadOnlyList<string> AllowedCommands { get; set; } = [];

    /// <summary>子进程调用超时（秒）</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>同时存活的 stdio 进程上限</summary>
    public int MaxProcesses { get; set; } = 4;
}

/// <summary>上下文压缩配置（Ai:Rag:Compaction）</summary>
public sealed class AiCompactionOptions
{
    /// <summary>是否调用 LLM 生成摘要；关闭时仅用规则摘要拼接，裁剪行为不变</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>触发比（0.1–0.95）：未压缩历史估算 token 达到可用预算该比例即触发摘要压缩</summary>
    public double TriggerRatio { get; set; } = 0.70;

    /// <summary>压缩后目标水位（0–1）</summary>
    public double TargetRatio { get; set; } = 0.50;

    /// <summary>任何情况下保底的最近轮数</summary>
    public int MinKeptTurns { get; set; } = 10;

    /// <summary>摘要长度 ≤ 预算 × 比例，且 ≤ <see cref="AiContextSummarizerMaxSummaryChars"/> 取小</summary>
    public double SummaryMaxRatio { get; set; } = 0.20;

    /// <summary>单条消息正文入库前截断上限（字符）</summary>
    public int MaxStoredContentChars { get; set; } = 20_000;

    /// <summary>摘要硬上限常量（与 <c>AiContextSummarizer.MaxSummaryChars</c> 同源，避免跨程序集依赖）</summary>
    public const int AiContextSummarizerMaxSummaryChars = 1_200;
}

/// <summary>知识库索引与检索护栏；所有上限在服务端强制执行</summary>
public sealed class AiRagOptions
{
    /// <summary>
    /// 检索候选规模上限：TopK / 重排候选 / 关键词候选的硬上限（docs/PRD/PRD-25 BUG-03）。
    /// <para>
    /// 提为命名常量而不是散落各处的字面量 100：启动期 <c>ConfigConsistencyValidator</c> 会拒绝超出本常量的配置，
    /// 运行期仅对用户传入的 TopK 生效并记告警；修改必须走容量评估，不允许静默钳制。
    /// </para>
    /// </summary>
    public const int MaxRetrievalCandidates = 100;

    public int MaxDocumentBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>单篇文档可索引的字符上限；超出视为“长度受限”并失败，需拆分文档或调大上限。</summary>
    public int MaxDocumentChars { get; set; } = 1_000_000;

    /// <summary>
    /// 单块字符软上限：<c>one</c> 预设与“全文不超过目标块”短路会产出整篇单块，
    /// 远超常规 embedding 窗口与上下文预算；超过该值只告警并写文档注记，不阻断索引
    /// （硬上限仍是 <see cref="MaxDocumentChars"/>）。0 表示不告警。
    /// </summary>
    public int OneChunkSoftLimit { get; set; } = 200_000;

    /// <summary>
    /// presentation 预设的单页软上限：单页正文超过该字符数视为异常大页，
    /// 记 Warning 并写文档注记（页内仍按分块目标拆分，不阻断索引）。0 表示不告警。
    /// </summary>
    public int PageChunkSoftLimit { get; set; } = 8_000;

    public int MaxPdfPages { get; set; } = 300;

    /// <summary>索引侧 OCR 页数上限：批处理允许更长预算，但仍有硬上限</summary>
    public int PdfOcrMaxPages { get; set; } = 50;

    /// <summary>索引侧 OCR 时长预算（秒）</summary>
    public int PdfOcrBudgetSeconds { get; set; } = 60;

    /// <summary>
    /// 视觉转录总开关（部署决策项，<c>Ai:Rag:VisionTranscriptionEnabled</c>）：
    /// 关闭时 <c>Vision</c> 解析档位按 <c>Enhanced</c> 处理，不可读页仅保留诊断。
    /// </summary>
    public bool VisionTranscriptionEnabled { get; set; }

    /// <summary>单文档送视觉模型的页数上限；超出页保留不可读诊断并记 Warning。</summary>
    public int VisionMaxPages { get; set; } = 50;

    /// <summary>单文档视觉转录时长预算（秒，渲染 + 模型调用合计）；耗尽后剩余页保留不可读诊断。</summary>
    public int VisionBudgetSeconds { get; set; } = 120;

    public int ChunkTargetChars { get; set; } = 500;
    public int ChunkOverlapChars { get; set; } = 80;

    /// <summary>
    /// 文件名加权嵌入权重 w（PRD F2.4）：块向量 = <c>w·embed(文件名) + (1-w)·embed(正文)</c>。
    /// <para>0–0.5；0 表示完全跳过文件名嵌入调用。属索引期参数，必须计入 digest。</para>
    /// </summary>
    public double FileNameEmbdWeight { get; set; } = 0.1;

    public int RetrievalTimeoutSeconds { get; set; } = 10;

/// <summary>
/// 注入片段的 token 预算（PRD F5.1）：上下文装配时累计分段 token，超过预算从低分片段起裁剪；
/// 0 或负数表示不限制。按 D12 属纯调优参数，只加属性，不落配置文件、不登记 manifest。
/// </summary>
public int CitationContextTokenBudget { get; set; } = 4_000;

    /// <summary>分块策略：<c>Recursive</c>（默认，中英文分隔符递归回退）或 <c>TokenAware</c>（按 token 窗口）。</summary>
    public string ChunkingStrategy { get; set; } = ChunkingStrategyRecursive;

    public const string ChunkingStrategyRecursive = "Recursive";
    public const string ChunkingStrategyTokenAware = "TokenAware";
    public const string ChunkingStrategyHierarchical = "Hierarchical";
    public const string ChunkingStrategySemantic = "Semantic";

    /// <summary>TokenAware 模式的目标 token 数（单块上限）。</summary>
    public int ChunkTargetTokens { get; set; } = 400;

    /// <summary>TokenAware 模式的重叠 token 数；必须小于 <see cref="ChunkTargetTokens"/>。</summary>
    public int ChunkOverlapTokens { get; set; } = 60;

    /// <summary>分块与上下文预算使用的 tokenizer 模型名（默认 gpt-4 → cl100k_base）。</summary>
    public string ChunkTokenizerModel { get; set; } = "gpt-4";

    /// <summary>上下文压缩（Ai:Rag:Compaction）：关闭时不调 LLM 摘要，只用规则拼接，不影响裁剪。</summary>
    public AiCompactionOptions Compaction { get; set; } = new();

    /// <summary>检索后处理：按余弦相似度去除近重复块。</summary>
    public bool EnableRedundancyFilter { get; set; } = true;

    /// <summary>去重阈值：候选块与已保留块余弦相似度 ≥ 该值即视为近重复丢弃（0~1）。</summary>
    public double RedundancyThreshold { get; set; } = 0.95;

    /// <summary>Lost-in-the-Middle 重排：将高相关块置于上下文首尾。默认关闭。</summary>
    public bool EnableLostInMiddle { get; set; }

    /// <summary>MMR 多样性选择：在去重与预算之间按“相关性-多样性”重排候选。默认关闭。</summary>
    public bool EnableMmr { get; set; }

    /// <summary>MMR 权衡系数：1=纯相关性，0=纯多样性（0~1）。</summary>
    public double MmrLambda { get; set; } = 0.5;

    /// <summary>上下文 token 预算：大于 0 时按排名从尾部整块丢弃超预算分段；0 表示不限制（沿用字符上限）。</summary>
    public int MaxContextTokens { get; set; }

    /// <summary>父子分块：小块召回、大块（父块）喂上下文。默认关闭。</summary>
    public bool ParentChildEnabled { get; set; }

    /// <summary>父块目标字符数（父子分块时，父块用于喂养上下文）。</summary>
    public int ParentChunkTargetChars { get; set; } = 1500;

    /// <summary>语义分块断点分位（0~1）：相邻句相似度低于该分位处切块；越小块越大。默认 0.25。</summary>
    public double SemanticBreakpointPercentile { get; set; } = 0.25;

    /// <summary>语义分块是否强制在结构化片段（section）边界断块，避免跨章节合并丢失标题与页码。</summary>
    public bool SemanticCrossSectionBreak { get; set; } = true;

    /// <summary>
    /// 块坐标契约自检开关：开启时每次分块后逐块校验坐标不变量，违反即索引失败；
    /// 关闭仅用于排障。
    /// </summary>
    public bool ChunkCoordinateStrict { get; set; } = true;

    /// <summary>多轮查询改写总开关：关闭后检索直接使用用户原文。</summary>
    public bool QueryCondenseEnabled { get; set; } = true;

    /// <summary>参与改写的最近历史轮数（1~10）。</summary>
    public int QueryCondenseMaxHistoryTurns { get; set; } = 3;

    /// <summary>改写输出字符上限；超出截断。</summary>
    public int QueryCondenseMaxOutputChars { get; set; } = 200;

    /// <summary>改写调用的独立超时（秒）；超时降级为原问题。</summary>
    public int QueryCondenseTimeoutSeconds { get; set; } = 3;

    /// <summary>Multi-Query 查询扩展总开关；默认关闭（成本放大，需评测证明收益）。</summary>
    public bool QueryExpandEnabled { get; set; }

    /// <summary>查询扩展最多产出的变体数（不含原查询）。</summary>
    public int QueryExpandMaxVariants { get; set; } = 3;

    /// <summary>查询扩展调用的独立超时（秒）；超时降级为单查询。</summary>
    public int QueryExpandTimeoutSeconds { get; set; } = 3;

    /// <summary>Embedding 结果缓存总开关；Redis 不可用时自动降级为不缓存。</summary>
    public bool EmbeddingCacheEnabled { get; set; } = true;

    /// <summary>Embedding 缓存 TTL（秒）。</summary>
    public int EmbeddingCacheTtlSeconds { get; set; } = 3600;

    /// <summary>向量写入瞬时错误的最大尝试次数（0 表示不重试）。</summary>
    public int VectorSyncMaxRetries { get; set; } = 3;

    /// <summary>向量写入重试的基础退避（毫秒）；按 1/4/16 倍递增并带抖动。</summary>
    public int VectorSyncRetryBaseMs { get; set; } = 200;

    /// <summary>PgVector 是否创建 HNSW 稠密向量索引。</summary>
    public bool PgVectorEnableHnsw { get; set; } = true;

    /// <summary>HNSW 维度上限：超过该维度（如 3072 维的大模型）跳过 HNSW，回落精确扫描。</summary>
    public int PgVectorHnswDimensionLimit { get; set; } = 2000;

    /// <summary>索引期关键词抽取总开关（LLM 调用，受块数/并发/时长预算约束）。</summary>
    public bool AutoKeywords { get; set; } = true;

    /// <summary>索引期问题生成总开关（LLM 成本敏感，默认关闭）。</summary>
    public bool AutoQuestions { get; set; }

    /// <summary>每块抽取的关键词条数。</summary>
    public int AutoKeywordsTopN { get; set; } = 3;

    /// <summary>每块生成的问题条数。</summary>
    public int AutoQuestionsTopN { get; set; } = 3;

    /// <summary>
    /// 索引期块级摘要总开关（PRD-25 §4.2.3，LLM 成本敏感默认关闭）：
    /// 对超长块生成一句话摘要，进向量拼接与关键词通道；引用仍以正文为准。
    /// </summary>
    public bool AutoSummary { get; set; }

    /// <summary>关键词/问题字段在关键词通道的权重（正文恒为 1，0~1）。</summary>
    public double KeywordChannelWeight { get; set; } = 0.8;

    /// <summary>单文档最多增强块数；超出部分留空并注记。</summary>
    public int MaxEnhanceBlocksPerDocument { get; set; } = 400;

    /// <summary>索引进度权重：解析阶段占比（四段按比例折算为 0–100）。</summary>
    public int IndexProgressParseWeight { get; set; } = 15;

    /// <summary>索引进度权重：分块阶段占比。</summary>
    public int IndexProgressChunkWeight { get; set; } = 25;

    /// <summary>索引进度权重：嵌入阶段占比。</summary>
    public int IndexProgressEmbedWeight { get; set; } = 55;

    /// <summary>索引进度权重：向量同步阶段占比（外部存储）。</summary>
    public int IndexProgressSyncWeight { get; set; } = 5;

    /// <summary>单文档增强 LLM 并发（1~16）。</summary>
    public int EnhanceConcurrency { get; set; } = 4;

    /// <summary>单文档增强总时长预算（秒）；耗尽后剩余块留空并注记。</summary>
    public int EnhanceTimeoutSeconds { get; set; } = 120;

    /// <summary>单块增强调用超时（秒）。</summary>
    public int EnhancePerChunkTimeoutSeconds { get; set; } = 20;

    /// <summary>单块送入增强提示词的字符上限；超长截断，避免单块把上下文预算挤爆。</summary>
    public int EnhanceMaxCharsPerChunk { get; set; } = 4000;

    /// <summary>
    /// 空结果降级重试总开关：首轮融合为空时先放宽阈值/TopK 再召回一次，仍为空且混合检索生效时
    /// 再跑一轮纯向量兜底（丢弃关键词约束，阈值归零）。
    /// </summary>
    public bool EmptyRetryEnabled { get; set; } = true;

    /// <summary>降级重试的阈值系数（0~1）；阈值 = 原阈值 × 系数，下限 0。</summary>
    public double EmptyRetryThresholdFactor { get; set; } = 0.8;

    /// <summary>降级重试的 TopK 倍数（1~5）。</summary>
    public int EmptyRetryTopKFactor { get; set; } = 2;

    /// <summary>
    /// 元数据过滤通道总开关：关闭后携带过滤条件的检索直接返回空（fail-closed），
    /// 不会返回过滤范围外的结果。
    /// </summary>
    public bool MetadataFilterEnabled { get; set; } = true;

    /// <summary>
    /// PDF 版面/表格分析总开关。版面与表格模型随 SimdPaddleOCR 包内置；模型加载失败时整体降级为
    /// 原文顺序（启动不因此拒绝启动），绝不伪造版面结果。
    /// </summary>
    public bool LayoutAnalysisEnabled { get; set; } = true;

    /// <summary>
    /// OCR 模型规格（<c>Ai:Rag:OcrModelSize</c>，docs/PRD/PRD-24 §7.1）：<c>Tiny</c>/<c>Small</c>/<c>Medium</c>。
    /// <para>非法值由 <c>ConfigConsistencyValidator</c> 拒绝启动；解析与默认值的唯一出口是
    /// <c>DocumentExtractionLimitsFactory</c>（抽取侧），本类只保存配置原值。</para>
    /// </summary>
    public string OcrModelSize { get; set; } = "Small";

    /// <summary>扫描页/图片是否做整页方向校正（文字层页不需要，渲染器已折算 <c>/Rotate</c>）</summary>
    public bool OrientationCorrectionEnabled { get; set; } = true;

    /// <summary>是否对需要识别的页做 UVDoc 文档展平；默认关闭（30MB 模型 + 全尺寸推理）</summary>
    public bool UnwarpEnabled { get; set; }

    /// <summary>是否做印章识别；关闭后版面中的印章区域按正文处理（不丢文字）</summary>
    public bool SealRecognitionEnabled { get; set; } = true;

    /// <summary>
    /// 是否对图形/表格/印章区域调用视觉模型生成语义描述（BUG-01 的“最后一公里”）。
    /// <para>纯图形区域没有任何文字时，没有描述就等于该区域在索引中不存在；有描述则建语义占位块（进关键词通道）。
    /// 属<b>部署决策项</b>：每次调用都是真实的视觉模型成本，默认关闭由部署按资产情况开启。</para>
    /// </summary>
    public bool RegionDescriptionEnabled { get; set; }

    /// <summary>区域描述模型键；为空取全局默认（优先支持视觉的聊天模型）</summary>
    public string? RegionDescribeModel { get; set; }

    /// <summary>单文件最多描述的区域数（超出部分跳过并记降级原因）；合法区间 0–200</summary>
    public int RegionDescribeMaxCount { get; set; } = 20;

    /// <summary>单文件区域描述时长预算（秒），超出后跳过剩余区域；0 表示不限时长</summary>
    public int RegionDescribeBudgetSeconds { get; set; } = 30;

    /// <summary>
    /// OCR 执行档位新旋钮（<c>Ai:Rag:Ocr</c>，docs/PRD/PRD-25 §6.1）：仅承载新增旋钮，
    /// 模型规格仍用上面的 <see cref="OcrModelSize"/> 扁平键；由
    /// <c>DocumentExtractionLimitsFactory</c> 单点映射。
    /// </summary>
    public AiRagOcrOptions Ocr { get; set; } = new();

    /// <summary>
    /// 版面/表格执行旋钮（<c>Ai:Rag:Layout</c>）：总开关见 <see cref="LayoutAnalysisEnabled"/>。
    /// </summary>
    public AiRagLayoutOptions Layout { get; set; } = new();

    /// <summary>关键词通道总开关：开启后在向量召回之外叠加分段关键字召回，再与向量结果做 RRF 融合</summary>
    public bool HybridSearchEnabled { get; set; } = true;

    /// <summary>关键词通道最多返回的分段数（进入 RRF 前）；LLM 取词不参与，仅本地匹配。不得超过 <see cref="MaxRetrievalCandidates"/>。</summary>
    public int HybridSearchCandidateLimit { get; set; } = 20;

    /// <summary>
    /// 关键词通道实现：<c>Auto</c>（默认，按数据库能力选 SQLite FTS5 / PostgreSQL pg_trgm，其余 LIKE）、
    /// <c>Like</c>（强制 LIKE 降级）、<c>SqliteFts</c>、<c>PostgresTrigram</c>（显式指定，仅对应数据库生效）。
    /// 全文索引不可用或查询词过短时自动回退 LIKE，不阻断检索。
    /// </summary>
    public string HybridSearchMode { get; set; } = HybridSearchModeAuto;

    public const string HybridSearchModeAuto = "Auto";
    public const string HybridSearchModeLike = "Like";
    public const string HybridSearchModeSqliteFts = "SqliteFts";
    public const string HybridSearchModePostgresTrigram = "PostgresTrigram";

    /// <summary>把配置值归一化为四个受支持模式之一；未知值按 <c>Auto</c> 处理。</summary>
    public static string NormalizeHybridSearchMode(string? mode)
        => string.Equals(mode, HybridSearchModeLike, StringComparison.OrdinalIgnoreCase)
            ? HybridSearchModeLike
            : string.Equals(mode, HybridSearchModeSqliteFts, StringComparison.OrdinalIgnoreCase)
                ? HybridSearchModeSqliteFts
                : string.Equals(mode, HybridSearchModePostgresTrigram, StringComparison.OrdinalIgnoreCase)
                    ? HybridSearchModePostgresTrigram
                    : HybridSearchModeAuto;

    /// <summary>跨通道融合算法：<c>WeightedSum</c>（默认，归一化分加权求和）/ <c>Rrf</c>（名次融合，可选保留）。</summary>
    public string FusionMode { get; set; } = FusionModeWeightedSum;

    public const string FusionModeWeightedSum = "WeightedSum";
    public const string FusionModeRrf = "Rrf";

    /// <summary>把配置值归一化为两种融合算法之一；未知值按 <c>WeightedSum</c> 处理。</summary>
    public static string NormalizeFusionMode(string? mode)
        => string.Equals(mode, FusionModeRrf, StringComparison.OrdinalIgnoreCase)
            ? FusionModeRrf
            : FusionModeWeightedSum;

    /// <summary>
    /// 加权融合中向量相似度的权重（0~1，默认 0.3）：<c>sim = (1-vw)·关键词分 + vw·向量分</c>。
    /// 库级 <c>vector_similarity_weight</c> 可覆盖；<c>Rrf</c> 模式下不生效。
    /// </summary>
    public double VectorSimilarityWeight { get; set; } = 0.3;

    /// <summary>结果重排总开关：关闭后忽略智能体选择的 Rerank 模型，直接使用融合排序</summary>
    public bool RerankEnabled { get; set; } = true;

    /// <summary>送入 Rerank 的候选数（大于 TopK，重排后再截断）；未配置重排模型时不生效。不得超过 <see cref="MaxRetrievalCandidates"/>。</summary>
    public int RerankCandidateLimit { get; set; } = 20;

    /// <summary>
    /// 送排单条文本上限（字符）：按中文约 1 字符≈1 token 保守估算；超过先截断再送重排。
    /// <para>防止历史脏数据（整张表格一个块）打穿重排模型的单条输入上限。</para>
    /// </summary>
    public int RerankMaxCharsPerDocument { get; set; } = 1500;

    /// <summary>
    /// 送排候选总量上限（字符）：对应重排模型「单次请求最大 Token」的最小口径（如 gte-rerank-v2 的 30000）；
    /// 预算用尽时停止追加，未入选候选由调用方按融合分数兜底排序，不直接丢弃。
    /// </summary>
    public int RerankMaxTotalChars { get; set; } = 20000;

    /// <summary>
    /// 库级 rank feature 的加分口径：最终分 = 融合分 + <see cref="TagWeight"/>·标签相似度 + 块重要度。
    /// <para>标签相似度来自元数据 schema 中声明 <c>important</c> 的字段（问题命中哪些标签值），
    /// 块重要度为文档首页块 / 标题块 / QA 块的固定加分。只在库级 <c>rank_feature_enabled=true</c> 时生效。</para>
    /// </summary>
    public AiRagRankFeatureOptions RankFeature { get; set; } = new();

    public int IndexBatchSize { get; set; } = 10;
    public int IndexLeaseMinutes { get; set; } = 5;
    public int MaxIndexAttempts { get; set; } = 3;
    public int VectorSyncLeaseMinutes { get; set; } = 2;
    public int VectorSyncBatchSize { get; set; } = 20;
    public int VectorSyncRetrySeconds { get; set; } = 30;
    public int VectorDeleteRetentionMinutes { get; set; } = 10;
}

/// <summary>rank feature 加分权重（查询期参数，不进入索引 digest）。</summary>
public sealed class AiRagRankFeatureOptions
{
    /// <summary>标签相似度乘数；标签来自元数据 schema 的 important 字段。</summary>
    public double TagWeight { get; set; } = 10;

    /// <summary>文档首页块加分。</summary>
    public double FirstPageWeight { get; set; } = 0.5;

    /// <summary>带标题（章节面包屑）块加分。</summary>
    public double HeadingWeight { get; set; } = 0.3;

    /// <summary>QA 块（带生成问题）加分。</summary>
    public double QuestionBlockWeight { get; set; } = 0.3;
}

/// <summary>向量存储配置；外部连接信息仅由部署注入</summary>
public sealed class AiVectorStoreOptions
{
    public const string BuiltIn = "BuiltIn";
    public const string PgVector = "PgVector";
    public const string Qdrant = "Qdrant";

    public string Provider { get; set; } = BuiltIn;
    public string CollectionPrefix { get; set; } = "mudadmin_ai";
    public string PgVectorConnectionString { get; set; } = "";
    public string QdrantEndpoint { get; set; } = "";
    public string QdrantApiKey { get; set; } = "";

    /// <summary>
    /// BuiltIn（进程内余弦）后端单知识库的分段数硬上限；0 表示不限制。
    /// <para>BuiltIn 定位为小规模零依赖兜底，超过上限时索引直接失败并给出切换指引。</para>
    /// </summary>
    public int BuiltInMaxChunks { get; set; } = 5000;

    public string? GetValidationError()
    {
        if (!string.Equals(Provider, BuiltIn, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Provider, PgVector, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Provider, Qdrant, StringComparison.OrdinalIgnoreCase))
        {
            return "Ai:VectorStore:Provider 仅支持 BuiltIn、PgVector 或 Qdrant";
        }
        if (string.IsNullOrWhiteSpace(CollectionPrefix) || CollectionPrefix.Length > 48
            || !char.IsAsciiLetter(CollectionPrefix[0]) && CollectionPrefix[0] != '_'
            || CollectionPrefix.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            return "Ai:VectorStore:CollectionPrefix 必须为不超过 48 位的字母、数字或下划线";
        }
        if (string.Equals(Provider, PgVector, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(PgVectorConnectionString))
        {
            return "PgVector 需要部署配置 Ai:VectorStore:PgVectorConnectionString";
        }
        if (string.Equals(Provider, Qdrant, StringComparison.OrdinalIgnoreCase)
            && (!Uri.TryCreate(QdrantEndpoint, UriKind.Absolute, out var endpoint)
                || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps)
                || !string.IsNullOrEmpty(endpoint.UserInfo)
                || !string.IsNullOrEmpty(endpoint.Query)
                || !string.IsNullOrEmpty(endpoint.Fragment)))
        {
            return "Qdrant 需要有效的 Ai:VectorStore:QdrantEndpoint";
        }
        return null;
    }
}

/// <summary>
/// OCR 执行旋钮（<c>Ai:Rag:Ocr</c>，docs/PRD/PRD-25 §6.1）：进程启动后固定，改配置需重启 Api/JobWorker。
/// 模型规格不在本节，仍取既有扁平键 <c>Ai:Rag:OcrModelSize</c>（由映射工厂单点写入执行档位）。
/// </summary>
public sealed class AiRagOcrOptions
{
    /// <summary>推理后端：Cpu/Auto/Vulkan/Metal；非法值由 ConfigConsistencyValidator 拒绝启动。</summary>
    public string Backend { get; set; } = "Cpu";

    /// <summary>全局并发 OCR 调用上限（1..16），同时作为单文档页面 worker 数。</summary>
    public int Concurrency { get; set; } = 2;

    /// <summary>CLS/REC 行并行数；0 = 组件默认 min(核数,4)。</summary>
    public int LineWorkerCount { get; set; }

    /// <summary>det 卷积内部线程；0 = 组件自动（最高 8）。</summary>
    public int DetIntraOpThreads { get; set; }

    /// <summary>裁剪/GPU 预处理 worker；0 = 组件自动。</summary>
    public int PreprocessWorkerCount { get; set; }

    /// <summary>det 输入长边上限（32..4096）。</summary>
    public int DetLimitSideLength { get; set; } = 960;

    /// <summary>det 框阈值（0..1）；显式设置后覆盖组件的模型感知默认。</summary>
    public double DetBoxThreshold { get; set; } = 0.45;

    /// <summary>det 扩张比（1..3）。</summary>
    public double DetUnclipRatio { get; set; } = 1.6;

    /// <summary>det 最大候选框（1..10000）。</summary>
    public int DetMaxCandidates { get; set; } = 3000;

    /// <summary>同行宽批处理行数；0 = 不显式设置（CPU 逐行、GPU 自动 16）。显式 0 会被组件拒绝。</summary>
    public int RecBatchLines { get; set; }

    /// <summary>像素空格恢复比例（0..10）；0 关闭。</summary>
    public double SpaceGapRatio { get; set; }

    /// <summary>页级协作超时秒数（5..600）；只阻断阶段之间，不能抢占同步推理。</summary>
    public int PageTimeoutSeconds { get; set; } = 60;

    /// <summary>低置信页判定阈值（0..1），仅诊断不影响内容。</summary>
    public double LowConfidenceThreshold { get; set; } = 0.6;
}

/// <summary>
/// 版面/表格旋钮（<c>Ai:Rag:Layout</c>，docs/PRD/PRD-25 §6.1）。
/// 版面总开关仍是既有扁平键 <c>Ai:Rag:LayoutAnalysisEnabled</c>。
/// </summary>
public sealed class AiRagLayoutOptions
{
    /// <summary>版面区域分数阈值（0..1）。</summary>
    public double ScoreThreshold { get; set; } = 0.5;

    /// <summary>版面/表格分类/表格结构全局并发上限（1..4）。</summary>
    public int Concurrency { get; set; } = 1;

    /// <summary>单页表格结构识别上限（超出降级为区域文本并记 table-limit）。</summary>
    public int MaxTablesPerPage { get; set; } = 12;
}

/// <summary>
/// 对话附件护栏（docs/需求说明-05-AI.md）：
/// 附件字节不进会话库，只在装配本轮消息时按 ossId 读取；文本抽取有页数/字符上限。
/// </summary>
public sealed class AiAttachmentOptions
{
    /// <summary>是否允许上传附件（总开关；关闭时请求携带附件一律拒绝）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>单轮最大附件数</summary>
    public int MaxFiles { get; set; } = 5;

    /// <summary>单轮最大图片数（含在 MaxFiles 内；视觉模型通常限制 4~8 张）</summary>
    public int MaxImages { get; set; } = 4;

    /// <summary>单个附件最大字节数（文本/图片统一；图片过大时模型也会失败）</summary>
    public int MaxBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>单个文本附件抽取后最大字符数（超出截断并提示）</summary>
    public int MaxFileChars { get; set; } = 32000;

    /// <summary>全部文本附件合计最大字符数（超出时从最早的开始丢弃）</summary>
    public int MaxTotalChars { get; set; } = 64000;

    /// <summary>PDF 最多解析页数（防止超长文档拖垮请求）</summary>
    public int MaxPdfPages { get; set; } = 200;

    /// <summary>
    /// 单文件 OCR 尝试页数上限（内嵌位图 + 整页渲染合计）；0 表示不做 OCR
    /// （docs/PRD/PRD-13-扫描件与转曲PDF识别能力完善-v1.0.md §4.5）。
    /// </summary>
    public int PdfOcrMaxPages { get; set; } = 30;

    /// <summary>单文件 OCR 时长预算（秒）；耗尽后剩余页直接计为不可读，不抛超时异常</summary>
    public int PdfOcrBudgetSeconds { get; set; } = 20;

    /// <summary>整页渲染分辨率（DPI）：150 时 A4 约 1240×1754，OCR 与视觉模型都够用</summary>
    public int PdfRenderDpi { get; set; } = 150;

    /// <summary>视觉兜底总开关：本地 OCR 仍无结果的页交由会话模型逐页转录</summary>
    public bool VisionFallbackEnabled { get; set; } = true;

    /// <summary>单文件送模型的页数上限（与主流视觉模型单请求图片数匹配）</summary>
    public int VisionFallbackMaxPages { get; set; } = 4;

    /// <summary>是否要求用户先确认"内容将发送给第三方模型"（合规默认开启）</summary>
    public bool RequireConsent { get; set; } = true;
}
