using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// AI 部署层配置（仅"改文件 + 重启"才该变的开关与护栏）：
/// 模型与 MCP 清单存库表由管理端维护，编排来自智能体发布快照。
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>单次请求超时最小值（秒）：模型级超时不得低于它</summary>
    public const int MinTimeoutSeconds = 5;

    /// <summary>总开关/紧急熔断：与"存在启用模型"取 AND，关闭后对话直接拒绝</summary>
    public bool Enabled { get; set; }

    /// <summary>全局兜底指令：仅当快照冻结提示词与模型级 system_prompt 都为空时生效</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>全局超时上限（秒）：模型级 timeout_seconds 取 min</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>单次请求最大入站消息条数（超过直接拒绝；服务端历史不占用该额度）</summary>
    public int MaxMessages { get; set; } = 20;

    /// <summary>会话活跃窗口（分钟）：超时未续聊则重置上下文（历史保留，不再送入模型）</summary>
    public int SessionTtlMinutes { get; set; } = 120;

    /// <summary>附件能力（配置节 Ai:Attachment；关闭后对话页不显示上传入口）</summary>
    public AiAttachmentOptions Attachment { get; set; } = new();

    public AiRagOptions Rag { get; set; } = new();

    public AiVectorStoreOptions VectorStore { get; set; } = new();

    /// <summary>长期记忆（部署开关 + 召回护栏）</summary>
    public AiMemoryOptions Memory { get; set; } = new();

    public AiReasoningOptions Reasoning { get; set; } = new();

    public AiRecommendationOptions Recommendation { get; set; } = new();

    public AiRemoteFileOptions RemoteFile { get; set; } = new();

    public AiMcpOptions Mcp { get; set; } = new();

    /// <summary>工具运行时护栏（内部调优，不落配置文件）</summary>
    public AiToolRuntimeOptions Tools { get; set; } = new();

    /// <summary>文件型技能（配置节 Ai:Skill；须登记 config.manifest.json）</summary>
    public AiSkillOptions Skill { get; set; } = new();

    /// <summary>系统文档只读工具（部署键只保留 Ai:DocumentTools:Enabled）</summary>
    public AiDocumentToolOptions DocumentTools { get; set; } = new();

    /// <summary>平台槽位提示词（部署键只保留 Ai:PromptSlots:Enabled 熔断开关）</summary>
    public AiPromptSlotOptions PromptSlots { get; set; } = new();

    /// <summary>自动任务运行时（Ai:Automation）：总开关默认关闭，开启后定时触发才落运行记录</summary>
    public AiAutomationOptions Automation { get; set; } = new();

    /// <summary>Push 运行（Ai:Push）：长任务/自动运行的 turn 生命周期、纠偏与分级停止</summary>
    public AiPushRuntimeOptions Push { get; set; } = new();

    /// <summary>交互对话运行态控制（Ai:Chat:RunControl）：进程内注册的停止/追加/查询护栏，默认开启</summary>
    public AiChatRunControlOptions Chat { get; set; } = new();

    /// <summary>对话中间件管道（Ai:Middleware；顺序覆盖为内部调优，默认不配即收敛）</summary>
    public AiMiddlewareOptions Middleware { get; set; } = new();

    /// <summary>模型循环运行时护栏（Ai:Model：瞬态重试、模型步数上限与终答合成兜底）</summary>
    public AiModelRuntimeOptions Model { get; set; } = new();
}

/// <summary>模型循环运行时护栏（Ai:Model）。</summary>
public sealed class AiModelRuntimeOptions
{
    public AiModelRetryOptions Retry { get; set; } = new();

    public AiModelStepOptions Steps { get; set; } = new();

    public AiModelSynthesisOptions Synthesis { get; set; } = new();

    public string? GetValidationError()
        => Retry.GetValidationError() ?? Steps.GetValidationError() ?? Synthesis.GetValidationError();
}

/// <summary>模型瞬态错误重试护栏（Ai:Model:Retry）。</summary>
public sealed class AiModelRetryOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>额外重试次数（不含首次调用）；总尝试次数 = 1 + MaxAttempts</summary>
    public int MaxAttempts { get; set; } = 2;

    public int BaseDelayMs { get; set; } = 400;

    public int MaxDelayMs { get; set; } = 4000;

    public string? GetValidationError()
    {
        if (MaxAttempts is < 1 or > 5)
        {
            return "Ai:Model:Retry:MaxAttempts 必须在 1~5 之间（额外重试次数）";
        }
        if (BaseDelayMs is < 0 or > 60_000 || MaxDelayMs < BaseDelayMs || MaxDelayMs > 60_000)
        {
            return "Ai:Model:Retry:BaseDelayMs 必须在 0~60000 之间且 MaxDelayMs 不小于 BaseDelayMs、不超过 60000";
        }
        return null;
    }
}

/// <summary>模型步数护栏（Ai:Model:Steps）。</summary>
public sealed class AiModelStepOptions
{
    /// <summary>单轮对话最大模型请求步数（非 Agentic 模式生效；Agentic 模式取档位预算）</summary>
    public int MaxStepsPerTurn { get; set; } = 20;

    public string? GetValidationError()
        => MaxStepsPerTurn is < 1 or > 200 ? "Ai:Model:Steps:MaxStepsPerTurn 必须在 1~200 之间" : null;
}

/// <summary>终答合成兜底护栏（Ai:Model:Synthesis）。</summary>
public sealed class AiModelSynthesisOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>独立合成模型键；为空取本轮模型/降级模型</summary>
    public string? ModelKey { get; set; }

    public int TimeoutSeconds { get; set; } = 30;

    public int MaxOutputTokens { get; set; } = 2048;

    public string? GetValidationError()
    {
        if (TimeoutSeconds is < 5 or > 120)
        {
            return "Ai:Model:Synthesis:TimeoutSeconds 必须在 5~120 之间";
        }
        if (MaxOutputTokens is < 256 or > 8192)
        {
            return "Ai:Model:Synthesis:MaxOutputTokens 必须在 256~8192 之间";
        }
        return null;
    }
}

/// <summary>
/// 对话中间件顺序护栏（Ai:Middleware；接线项，禁止随意修改）：
/// 仅允许在应急排障时覆盖单个中间件的 <c>Order</c>，键取中间件类型名（不含命名空间）。
/// 未列出的中间件保持自身默认值；缺失/未知键忽略，排序稳定性由类型全名兜底。
/// </summary>
public sealed class AiMiddlewareOptions
{
    /// <summary>中间件类型名 → 升序 Order（小者在外层）；空字典表示全默认</summary>
    public Dictionary<string, int> Order { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Push 运行护栏（Ai:Push；须登记 config.manifest.json）：默认整体关闭，交互短问答不受影响；
/// 开启后仅对自动运行或指定智能体的长任务轮次启用纠偏/停止，交互短问答保持请求-响应。
/// </summary>
public sealed class AiPushRuntimeOptions
{
    /// <summary>总开关；false 时运行时不登记 turn、preempt/stop 一律 not_running</summary>
    public bool Enabled { get; set; }

    /// <summary>纠偏信号超时毫秒：安全边界未在窗口内消费即忽略并提示</summary>
    public int PreemptTimeoutMs { get; set; } = 5_000;

    /// <summary>运行租约秒数：长任务心跳续租，超时未续即被回收归位 idle</summary>
    public int LeaseSeconds { get; set; } = 120;
}

/// <summary>
/// 交互对话运行态控制护栏（Ai:Chat:RunControl；须登记 config.manifest.json）：
/// 只影响进程内交互注册表，不写库、不产生额外模型调用；关闭后停止/追加一律拒绝且不登记。
/// </summary>
public sealed class AiChatRunControlOptions
{
    /// <summary>总开关；false 时不登记交互运行，stop/append 返回 not_running</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>graceful 停止收口等待上限（秒，1~60）；超时由调用方按 immediate 兜底</summary>
    public int StopGraceSeconds { get; set; } = 5;

    /// <summary>单轮追加输入条数上限（1~10）</summary>
    public int MaxAppendInputs { get; set; } = 3;

    /// <summary>可追加时间窗（秒，10~600）：窗口外的迟到输入不再入队</summary>
    public int AppendWindowSeconds { get; set; } = 120;

    /// <summary>单条追加内容字节上限（256~65536）</summary>
    public int MaxPendingInputBytes { get; set; } = 8_192;

    public string? GetValidationError()
    {
        if (StopGraceSeconds is < 1 or > 60)
        {
            return "Ai:Chat:RunControl:StopGraceSeconds 必须在 1~60 之间";
        }
        if (MaxAppendInputs is < 1 or > 10)
        {
            return "Ai:Chat:RunControl:MaxAppendInputs 必须在 1~10 之间";
        }
        if (AppendWindowSeconds is < 10 or > 600)
        {
            return "Ai:Chat:RunControl:AppendWindowSeconds 必须在 10~600 之间";
        }
        return MaxPendingInputBytes is < 256 or > 65536
            ? "Ai:Chat:RunControl:MaxPendingInputBytes 必须在 256~65536 之间"
            : null;
    }
}

/// <summary>
/// AI 自动任务运行时护栏（Ai:Automation）：仅"改文件 + 重启"才该变的部署级开关，
/// 任务级策略（白名单/预算/身份模式）在 sys_job.job_params，不在此处。
/// </summary>
public sealed class AiAutomationOptions
{
    /// <summary>总开关；false 时执行器拒绝投递运行记录（默认关闭，开启需显式治理确认）</summary>
    public bool Enabled { get; set; }

    /// <summary>运行时并发上限（同时运行的实例数；超限任务留在 Pending 等下一轮）</summary>
    public int MaxConcurrentRuns { get; set; } = 2;

    /// <summary>失败后可重试次数上限（超过转 Failed）</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>任务未指定轮次预算时的默认值</summary>
    public int MaxTurnsDefault { get; set; } = 10;

    /// <summary>任务未指定墙钟超时的默认值（秒）</summary>
    public int TimeoutSecondsDefault { get; set; } = 300;

    /// <summary>运行租约与续期间隔（秒）；超时视为实例掉线，可被回收重领</summary>
    public int LeaseSeconds { get; set; } = 30;

    /// <summary>运行时轮询间隔（秒）；触发端与运行端跨进程，实时性由此保证</summary>
    public int PollSeconds { get; set; } = 5;

    /// <summary>Pending 拾取延迟（秒）：刚落库的记录延迟一个周期再被领取，避免同进程内自我唤醒</summary>
    public int PickupDelaySeconds { get; set; } = 10;
}

/// <summary>
/// 平台槽位提示词（Ai:PromptSlots）：槽位正文是提示词资产、保存即生效，
/// 本类只保留"一键回退内置常量"的部署级熔断。
/// </summary>
public sealed class AiPromptSlotOptions
{
    /// <summary>置 false 后所有槽位立即回退内置指令（应对坏提示词扩散）；默认开启</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// 工具运行时护栏：超时、单轮调用次数、单轮结果字符预算、单条硬上限与动态检索阈值。
/// 除 <see cref="DynamicSearchThreshold"/> 外的项目为内部调优，偏离默认值由部署注入 Ai__Tools__* 环境变量。
/// </summary>
public sealed class AiToolRuntimeOptions
{
    /// <summary>单次工具调用超时（秒）；超时返回可读错误，不中断整轮对话</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>单轮工具调用次数上限（业务/MCP 工具共用）</summary>
    public int MaxCallsPerTurn { get; set; } = 8;

    /// <summary>单轮挂载工具数上限（内置→业务→技能→MCP 裁剪，超出记 Warning）</summary>
    public int MaxToolsPerTurn { get; set; } = 20;

    public int MaxTotalResultChars { get; set; } = 48_000;

    /// <summary>单条结果字符硬上限；必须 ≤ <see cref="MaxTotalResultChars"/></summary>
    public int HardResultCharsCap { get; set; } = 24_000;

    /// <summary>
    /// 动态工具检索阈值：授权后候选工具数超过该值才启用 search_tools 元工具，
    /// 未超过时全量挂载（默认 40，部署可调）。
    /// </summary>
    public int DynamicSearchThreshold { get; set; } = 40;

    /// <summary>只读工具并发上限（1~16）；写/执行/网络类工具共用单飞串行门</summary>
    public int MaxParallelReadOnly { get; set; } = 4;
}

/// <summary>
/// 文件型技能护栏（Ai:Skill，须登记 config.manifest.json）：
/// 只允许"提示词指令包 + 只读资源注入"，不支持任意脚本执行。
/// </summary>
public sealed class AiSkillOptions
{
    /// <summary>技能管理面写操作（上传/启停/删除）总开关；关闭后命令层统一拦截</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>ZIP 包字节上限</summary>
    public int MaxPackageBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>单文件字节上限</summary>
    public int MaxEntryBytes { get; set; } = 500 * 1024;

    /// <summary>ZIP 条目数上限</summary>
    public int MaxEntries { get; set; } = 50;

    /// <summary>ZIP 解压后累计字节上限（防压缩炸弹；≤0 表示不限制）</summary>
    public long MaxTotalUncompressedBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>允许的扩展名白名单（小写含点）</summary>
    public IReadOnlyList<string> AllowedExtensions { get; set; } =
        [".md", ".txt", ".json", ".csv", ".yaml"];

    /// <summary>技能正文注入单次工具结果上限（字符；SKILL.md 自身 20k 上限由领域层校验）</summary>
    public int MaxInjectChars { get; set; } = 8_000;

    /// <summary>单轮资源读取次数上限（与文档预算分账，互不占用）</summary>
    public int MaxResourceReadsPerTurn { get; set; } = 10;

    /// <summary>单轮资源读取总字符上限</summary>
    public int MaxResourceCharsPerTurn { get; set; } = 20_000;

    /// <summary>单次资源读取返回上限（路径/偏移/正文由工具按值裁剪）</summary>
    public int MaxResourceCharsPerRead { get; set; } = 8_000;

    /// <summary>本轮全部技能注入共享预算（元信息行 + 依赖行 + 正文）</summary>
    public int MaxTotalInjectCharsPerTurn { get; set; } = 24_000;

    /// <summary>本轮最多装载技能数（超出按装配顺序从尾部裁剪）</summary>
    public int MaxSkillsPerTurn { get; set; } = 5;
}

/// <summary>
/// 系统文档只读工具护栏（Ai:DocumentTools）：读取次数与字符预算独立计价，不与通用工具混算。
/// </summary>
public sealed class AiDocumentToolOptions
{
    /// <summary>总开关；关闭后工具从目录与授权页消失</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>单次检索返回条数（1–20）</summary>
    public int MaxSearchResults { get; set; } = 10;

    public int MaxReadChars { get; set; } = 8_000;

    /// <summary>单次解析字符上限（超过只返回前 N 字符并标记解析截断）</summary>
    public int MaxParseChars { get; set; } = 60_000;

    public int MaxPdfPages { get; set; } = 30;

    /// <summary>工具链路 OCR 页数上限：整条调用受 30s 硬超时约束，预算必须更紧</summary>
    public int PdfOcrMaxPages { get; set; } = 10;

    public int PdfOcrBudgetSeconds { get; set; } = 10;

    public int MaxBytes { get; set; } = 20 * 1024 * 1024;

    public int MaxReadsPerTurn { get; set; } = 4;

    public int MaxReadCharsPerTurn { get; set; } = 32_000;

    public int TimeoutSeconds { get; set; } = 30;

    public int MaxProposalChars { get; set; } = 20_000;

    public int MaxProposalSheets { get; set; } = 10;

    public int MaxProposalRows { get; set; } = 10_000;

    /// <summary>文档提案有效期（分钟）；超时后确认端点按已过期处理</summary>
    public int ProposalTtlMinutes { get; set; } = 10;
}

/// <summary>长期记忆配置（Ai:Memory）</summary>
public sealed class AiMemoryOptions
{
    /// <summary>总开关（关闭后不召回、不挂载记忆工具；与智能体级开关取 AND）</summary>
    public bool Enabled { get; set; }

    public int MaxRecall { get; set; } = 3;

    /// <summary>召回最低综合分：相关性×0.7 + 重要度归一×0.3 + 封顶热度项，总分≤1（默认 0.55）</summary>
    public double MinScore { get; set; } = 0.55;

    public int MaxContentChars { get; set; } = 2_000;

    /// <summary>单用户活跃记忆条数上限（超过后拒绝新增）</summary>
    public int MaxItemsPerUser { get; set; } = 500;

    /// <summary>召回独立超时（毫秒）；超时按"无记忆"继续</summary>
    public int RecallTimeoutMs { get; set; } = 1_500;

    /// <summary>向量双通道开关（默认关）：写库成功即异步同步到记忆集合，召回双通道 RRF 融合</summary>
    public bool VectorEnabled { get; set; }
}

/// <summary>思考过程配置（Ai:Reasoning）</summary>
public sealed class AiReasoningOptions
{
    public bool Enabled { get; set; }

    /// <summary>是否允许模型/智能体选择 Full 输出（完整思考链）</summary>
    public bool AllowFullOutput { get; set; }

    /// <summary>是否把思考内容落库（sys_ai_chat_turn.reasoning_content）；默认落库，重载历史会话可回放推理</summary>
    public bool Persist { get; set; } = true;

    /// <summary>落库思考内容的字符上限（超出截断）</summary>
    public int MaxPersistChars { get; set; } = 8_000;
}

/// <summary>推荐问题配置（Ai:Recommendation）</summary>
public sealed class AiRecommendationOptions
{
    /// <summary>总开关（与智能体级开关取 AND）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>生成独立超时（毫秒）；超时静默不下发</summary>
    public int TimeoutMs { get; set; } = 2_000;

    public int MaxQuestions { get; set; } = 3;

    public int MaxQuestionChars { get; set; } = 30;
}

/// <summary>
/// 远程文件解析抽取护栏（Ai:RemoteFile）。出站开关与白名单不在本节，
/// 统一由 Outbound:AiRemoteFile 表达，Mode=Disabled 即该能力整体关闭。
/// </summary>
public sealed class AiRemoteFileOptions
{
    public int MaxBytes { get; set; } = 20 * 1024 * 1024;

    public int MaxChars { get; set; } = 50_000;

    public int MaxPages { get; set; } = 100;

    public int PdfOcrMaxPages { get; set; } = 10;

    public int PdfOcrBudgetSeconds { get; set; } = 10;

    public int TimeoutSeconds { get; set; } = 30;
}

/// <summary>MCP 客户端配置（Ai:Mcp）</summary>
public sealed class AiMcpOptions
{
    public AiMcpStdioOptions Stdio { get; set; } = new();
}

/// <summary>MCP stdio 传输安全边界</summary>
public sealed class AiMcpStdioOptions
{
    public bool Enabled { get; set; }

    /// <summary>允许启动的命令白名单（空 = 不允许任何命令）</summary>
    public IReadOnlyList<string> AllowedCommands { get; set; } = [];

    public int TimeoutSeconds { get; set; } = 60;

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

    public int MaxStoredContentChars { get; set; } = 20_000;

    /// <summary>摘要硬上限常量（与 AiContextSummarizer.MaxSummaryChars 同源）</summary>
    public const int AiContextSummarizerMaxSummaryChars = 1_200;
}

/// <summary>知识库索引与检索护栏；所有上限在服务端强制执行</summary>
public sealed class AiRagOptions
{
    /// <summary>检索候选规模硬上限（默认 200）；启动期 ConfigConsistencyValidator 拒绝超出它的通道配置</summary>
    public int MaxRetrievalCandidates { get; set; } = 200;

    /// <summary>向量粗排池大小（进入融合前的 KNN 取数），须不小于用户 TopK 上限</summary>
    public int CoarseTopK { get; set; } = 512;

    /// <summary>单篇知识文档大小上限（默认 128MB，与 Kestrel 请求体闸门同步生效）</summary>
    public int MaxDocumentBytes { get; set; } = 128 * 1024 * 1024;

    /// <summary>
    /// 默认解析档位（文档未显式指定时生效）：local/mineru/docling；
    /// 外部档依赖部署注入的 ExternalParser 连接信息，失败自动回落本地。
    /// </summary>
    public string ParseProfile { get; set; } = "local";

    /// <summary>邮件/Epub 附件是否参与索引的全局默认；文档行可覆盖，单个附件失败只跳过该附件</summary>
    public bool AttachIndexEnabled { get; set; } = true;

    /// <summary>
    /// JSONL 每行进入正文的字段白名单（按声明顺序拼接）；空数组表示沿用抽取器内置默认。
    /// </summary>
    public string[] JsonlFieldWhitelist { get; set; } = [];

    /// <summary>
    /// 多模态块总开关：开启后图片产出媒体引用（UTF-16 偏移锚点 + OSS 缩略图键），
    /// 并经视觉模型生成描述进关键词通道；描述不作为可引用正文。默认关闭（额外视觉调用成本）。
    /// </summary>
    public bool MediaRefsEnabled { get; set; }

    /// <summary>
    /// 内置向量库规模告警阈值：可见范围内已发布分段总量超过该值时告警，
    /// ops/status 给出迁移 PgVector/Qdrant 的建议；0 关闭告警。默认 20 万。
    /// </summary>
    public int BuiltInVectorScaleWarningChunks { get; set; } = 200_000;

    /// <summary>外部解析器连接参数（Ai:Rag:ExternalParser:*）；URL 与令牌只由部署注入，不落共享配置</summary>
    public AiExternalParserOptions ExternalParser { get; set; } = new();

    /// <summary>单篇文档可索引字符上限；超出视为长度受限并失败，需拆分文档或调大上限</summary>
    public int MaxDocumentChars { get; set; } = 1_000_000;

    /// <summary>单块字符软上限：超限只告警并写注记，不阻断索引；0 不告警</summary>
    public int OneChunkSoftLimit { get; set; } = 200_000;

    /// <summary>presentation 单页软上限：超限记 Warning 并写注记，不阻断索引；0 不告警</summary>
    public int PageChunkSoftLimit { get; set; } = 8_000;

    public int MaxPdfPages { get; set; } = 300;

    /// <summary>索引侧 OCR 页数上限：批处理允许更长预算，但仍有硬上限</summary>
    public int PdfOcrMaxPages { get; set; } = 50;

    public int PdfOcrBudgetSeconds { get; set; } = 60;

    /// <summary>视觉转录总开关（Ai:Rag:VisionTranscriptionEnabled）：关闭时 Vision 档位按 Enhanced 处理</summary>
    public bool VisionTranscriptionEnabled { get; set; }

    /// <summary>单文档送视觉模型的页数上限；超出页保留不可读诊断并记 Warning</summary>
    public int VisionMaxPages { get; set; } = 50;

    /// <summary>单文档视觉转录时长预算（秒），耗尽后剩余页保留不可读诊断</summary>
    public int VisionBudgetSeconds { get; set; } = 120;

    public int ChunkTargetChars { get; set; } = 500;
    public int ChunkOverlapChars { get; set; } = 80;

    /// <summary>文件名加权嵌入权重 w（0–0.5）：块向量 = w·embed(文件名)+(1-w)·embed(正文)</summary>
    public double FileNameEmbdWeight { get; set; } = 0.1;

    public int RetrievalTimeoutSeconds { get; set; } = 10;

    /// <summary>注入片段 token 预算：超预算从低分片段起裁剪；0 或负数不限制</summary>
public int CitationContextTokenBudget { get; set; } = 4_000;

    /// <summary>分块策略：Recursive（默认）/ TokenAware / Hierarchical / Semantic</summary>
    public string ChunkingStrategy { get; set; } = ChunkingStrategyRecursive;

    public const string ChunkingStrategyRecursive = "Recursive";
    public const string ChunkingStrategyTokenAware = "TokenAware";
    public const string ChunkingStrategyHierarchical = "Hierarchical";
    public const string ChunkingStrategySemantic = "Semantic";

    public int ChunkTargetTokens { get; set; } = 400;

    /// <summary>TokenAware 模式的重叠 token 数；必须小于 <see cref="ChunkTargetTokens"/></summary>
    public int ChunkOverlapTokens { get; set; } = 60;

    /// <summary>递归回退分隔符表（覆盖内置默认表）；null/空表示用默认</summary>
    public string[]? ChunkDelimiters { get; set; }

    /// <summary>父子模式子块分隔符表；null 表示沿用 <see cref="ChunkDelimiters"/></summary>
    public string[]? ChunkChildrenDelimiters { get; set; }

    /// <summary>库级重叠百分比全局默认（0~50，按目标上限换算，优先于固定重叠值）</summary>
    public int? ChunkOverlappedPercent { get; set; }

    /// <summary>表格块携带的前置上下文字符数（0 不携带）</summary>
    public int TableContextSize { get; set; }

    /// <summary>图片页块携带的相邻上下文字符数（0 不携带）</summary>
    public int ImageContextSize { get; set; }

    /// <summary>分块与上下文预算使用的 tokenizer 模型名（默认 gpt-4 → cl100k_base）</summary>
    public string ChunkTokenizerModel { get; set; } = "gpt-4";

    /// <summary>
    /// 外部词表资产根目录（部署注入，如 /var/lib/mudadmin/tokenizers）；模型卡
    /// <c>TokenizerAssetId</c> 在该目录下解析。空表示只用内置编码，资产缺失会显式留痕而不静默。
    /// </summary>
    public string? TokenizerAssetDirectory { get; set; }

    public AiCompactionOptions Compaction { get; set; } = new();

    /// <summary>检索后处理：按余弦相似度去除近重复块</summary>
    public bool EnableRedundancyFilter { get; set; } = true;

    /// <summary>
    /// 召回入口过滤零长正文占位块（默认开）：占位块不再与正文块同权竞争 TopK；
    /// 仅在其关键词命中时作为补充候选注入，避免稀释正文召回。
    /// </summary>
    public bool FilterEmptyPlaceholderChunks { get; set; } = true;

    /// <summary>去重阈值：与已保留块余弦相似度 ≥ 该值即丢弃（0~1）</summary>
    public double RedundancyThreshold { get; set; } = 0.95;

    /// <summary>Lost-in-the-Middle 重排：高相关块置于上下文首尾。默认关闭</summary>
    public bool EnableLostInMiddle { get; set; }

    /// <summary>MMR 多样性选择：按"相关性-多样性"重排候选。默认关闭</summary>
    public bool EnableMmr { get; set; }

    /// <summary>MMR 权衡系数：1=纯相关性，0=纯多样性（0~1）</summary>
    public double MmrLambda { get; set; } = 0.5;

    /// <summary>上下文 token 预算：大于 0 时按排名从尾部整块丢弃超预算分段；0 不限制</summary>
    public int MaxContextTokens { get; set; }

    /// <summary>父子分块：小块召回、大块喂上下文。默认关闭</summary>
    public bool ParentChildEnabled { get; set; }

    public int ParentChunkTargetChars { get; set; } = 1500;

    /// <summary>语义分块断点分位（0~1）：相邻句相似度低于该分位处切块。默认 0.25</summary>
    public double SemanticBreakpointPercentile { get; set; } = 0.25;

    /// <summary>语义分块是否强制在结构化片段边界断块，避免跨章节合并丢失标题与页码</summary>
    public bool SemanticCrossSectionBreak { get; set; } = true;

    /// <summary>块坐标契约自检：开启时逐块校验，违反即索引失败；关闭仅用于排障</summary>
    public bool ChunkCoordinateStrict { get; set; } = true;

    /// <summary>多轮查询改写总开关：关闭后直接使用用户原文</summary>
    public bool QueryCondenseEnabled { get; set; } = true;

    /// <summary>参与改写的最近历史轮数（1~10）</summary>
    public int QueryCondenseMaxHistoryTurns { get; set; } = 3;

    public int QueryCondenseMaxOutputChars { get; set; } = 200;

    /// <summary>改写模型调用的独立超时（秒，不含槽位指令读取）；超时降级为原问题。非流式生成 + 冷 TLS 握手常超 3s，默认 30s</summary>
    public int QueryCondenseTimeoutSeconds { get; set; } = 30;

    /// <summary>Multi-Query 查询扩展总开关；默认关闭（成本放大，需评测证明收益）</summary>
    public bool QueryExpandEnabled { get; set; }

    public int QueryExpandMaxVariants { get; set; } = 3;

    /// <summary>查询扩展调用的独立超时（秒）；超时降级为单查询</summary>
    public int QueryExpandTimeoutSeconds { get; set; } = 3;

    /// <summary>Embedding 结果缓存总开关；Redis 不可用时自动降级为不缓存</summary>
    public bool EmbeddingCacheEnabled { get; set; } = true;

    public int EmbeddingCacheTtlSeconds { get; set; } = 3600;

    /// <summary>单次 embedding 请求的最大输入条数（供应商普遍限制批量 16）</summary>
    public int EmbeddingBatchSize { get; set; } = 16;

    /// <summary>单文档嵌入阶段最多处理块数；超出部分字段留空 + 注记，不整体失败</summary>
    public int EmbedBudgetBlocksPerDocument { get; set; } = 400;

    /// <summary>单文档嵌入阶段总时长预算（秒）；耗尽后停止派发，已完成结果保留</summary>
    public int EmbedBudgetTotalSeconds { get; set; } = 600;

    /// <summary>向量写入瞬时错误的最大尝试次数（0 表示不重试）</summary>
    public int VectorSyncMaxRetries { get; set; } = 3;

    /// <summary>向量写入重试的基础退避（毫秒）；按 1/4/16 倍递增并带抖动</summary>
    public int VectorSyncRetryBaseMs { get; set; } = 200;

    public bool PgVectorEnableHnsw { get; set; } = true;

    /// <summary>HNSW 维度上限：超过该维度跳过 HNSW，回落精确扫描</summary>
    public int PgVectorHnswDimensionLimit { get; set; } = 2000;

    /// <summary>索引期关键词抽取总开关（LLM 调用，受块数/并发/时长预算约束）</summary>
    public bool AutoKeywords { get; set; } = true;

    /// <summary>索引期问题生成总开关（LLM 成本敏感，默认关闭）</summary>
    public bool AutoQuestions { get; set; }

    public int AutoKeywordsTopN { get; set; } = 3;

    public int AutoQuestionsTopN { get; set; } = 3;

    /// <summary>索引期块级摘要总开关：超长块生成一句话摘要进向量拼接与关键词通道</summary>
    public bool AutoSummary { get; set; }

    /// <summary>关键词/问题字段在关键词通道的权重（正文恒为 1，0~1）</summary>
    public double KeywordChannelWeight { get; set; } = 0.8;

    /// <summary>句级引用归因总开关：默认关闭；开启后答案按句与注入片段做向量比对并补候选 marker</summary>
    public bool SentenceCitationEnabled { get; set; }

    /// <summary>句级归因仅对长度不超过该字符数的答案启用（默认 8000）</summary>
    public int SentenceCitationMaxAnswerChars { get; set; } = 8_000;

    /// <summary>短于该字符数的句子不参与归因，避免给语气词/标题碎片挂引用</summary>
    public int SentenceCitationMinSentenceChars { get; set; } = 8;

    /// <summary>单句最多挂接的引用条数（1~8）</summary>
    public int SentenceCitationMaxPerSentence { get; set; } = 4;

    /// <summary>句级归因起始相似度阈值（0~1），每轮按衰减系数下探直到下限</summary>
    public double SentenceCitationThreshold { get; set; } = 0.63;

    /// <summary>阈值逐轮衰减系数（0~1）</summary>
    public double SentenceCitationThresholdFactor { get; set; } = 0.8;

    /// <summary>阈值下限（0~1），下探到该值后停止放宽</summary>
    public double SentenceCitationMinThreshold { get; set; } = 0.3;

    /// <summary>Claim Filter 总开关：默认关闭；仅在智能体模式或库级开关开启时生效</summary>
    public bool ClaimFilterEnabled { get; set; }

    /// <summary>
    /// 无证据断言处理档位：Warning（默认，只提示不篡改原文）/ Strict（低相关句改写为「根据资料无法确认」）。
    /// </summary>
    public string ClaimFilterMode { get; set; } = ClaimFilterModeWarning;

    public const string ClaimFilterModeWarning = "Warning";
    public const string ClaimFilterModeStrict = "Strict";

    /// <summary>把配置值归一化为两种档位之一；未知值按 Warning 处理</summary>
    public static string NormalizeClaimFilterMode(string? mode)
        => string.Equals(mode, ClaimFilterModeStrict, StringComparison.OrdinalIgnoreCase)
            ? ClaimFilterModeStrict
            : ClaimFilterModeWarning;

    /// <summary>句子被判定「无证据支持」的 prob 阈值（0~1），默认 0.5</summary>
    public double ClaimThreshold { get; set; } = 0.5;

    /// <summary>阈值逐轮回落系数（0~1）：首轮删除比例过高时放宽判定，避免大面积误删</summary>
    public double ClaimThresholdRelaxFactor { get; set; } = 0.8;

    /// <summary>阈值回落下限（0~1）；仍超过删除比例护栏时整答案回退</summary>
    public double ClaimThresholdFloor { get; set; } = 0.2;

    /// <summary>删除比例护栏（0~1）：超过即整答案回退为「根据资料无法确认」</summary>
    public double ClaimMaxRemovalRatio { get; set; } = 0.3;

    /// <summary>Claim 判定单轮超时（秒）；推理型模型首轮思考较慢，默认给足时间</summary>
    public int ClaimTimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Agentic 检索总开关（默认关闭）：开启后由对话链路执行多轮「检索→阅读命中块→追问子查询」循环，
    /// 每轮复用同一可见性目标集合，候选与耗时计入预算并写入用量与 trace。
    /// </summary>
    public bool AgenticRetrievalEnabled { get; set; }

    /// <summary>Agentic 检索预算与证据治理（Ai:Rag:Agentic；总开关见 AgenticRetrievalEnabled）</summary>
    public AiRagAgenticOptions Agentic { get; set; } = new();

    /// <summary>单文档最多增强块数；超出部分留空并注记</summary>
    public int MaxEnhanceBlocksPerDocument { get; set; } = 400;

    public int IndexProgressParseWeight { get; set; } = 15;

    public int IndexProgressChunkWeight { get; set; } = 25;

    public int IndexProgressEmbedWeight { get; set; } = 55;

    public int IndexProgressSyncWeight { get; set; } = 5;

    /// <summary>单文档增强 LLM 并发（1~16）</summary>
    public int EnhanceConcurrency { get; set; } = 4;

    /// <summary>单文档增强总时长预算（秒）；耗尽后剩余块留空并注记</summary>
    public int EnhanceTimeoutSeconds { get; set; } = 120;

    public int EnhancePerChunkTimeoutSeconds { get; set; } = 20;

    public int EnhanceMaxCharsPerChunk { get; set; } = 4000;

    /// <summary>空结果降级重试总开关：首轮为空先放宽阈值/TopK，仍为空再跑一轮纯向量兜底</summary>
    public bool EmptyRetryEnabled { get; set; } = true;

    /// <summary>降级重试的阈值系数（0~1）；阈值 = 原阈值 × 系数，下限 0</summary>
    public double EmptyRetryThresholdFactor { get; set; } = 0.8;

    /// <summary>降级重试的 TopK 倍数（1~5）</summary>
    public int EmptyRetryTopKFactor { get; set; } = 2;

    /// <summary>元数据过滤通道总开关：关闭后带过滤条件的检索直接返回空（fail-closed）</summary>
    public bool MetadataFilterEnabled { get; set; } = true;

    /// <summary>PDF 版面/表格分析总开关：模型加载失败时降级为原文顺序，不拒绝启动</summary>
    public bool LayoutAnalysisEnabled { get; set; } = true;

    /// <summary>OCR 模型规格：Tiny/Small/Medium；非法值由 ConfigConsistencyValidator 拒绝启动</summary>
    public string OcrModelSize { get; set; } = "Small";

    /// <summary>扫描页/图片是否做整页方向校正（文字层页不需要）</summary>
    public bool OrientationCorrectionEnabled { get; set; } = true;

    /// <summary>是否做 UVDoc 文档展平；默认关闭（30MB 模型 + 全尺寸推理）</summary>
    public bool UnwarpEnabled { get; set; }

    /// <summary>是否做印章识别；关闭后印章区域按正文处理（不丢文字）</summary>
    public bool SealRecognitionEnabled { get; set; } = true;

    /// <summary>是否对图形/表格/印章区域调用视觉模型生成语义描述（部署决策项，默认关）</summary>
    public bool RegionDescriptionEnabled { get; set; }

    /// <summary>区域描述模型键；为空取全局默认（优先支持视觉的聊天模型）</summary>
    public string? RegionDescribeModel { get; set; }

    /// <summary>单文件最多描述的区域数（合法区间 0–200）</summary>
    public int RegionDescribeMaxCount { get; set; } = 20;

    /// <summary>单文件区域描述时长预算（秒），超出后跳过剩余区域；0 不限时长</summary>
    public int RegionDescribeBudgetSeconds { get; set; } = 30;

    public AiRagOcrOptions Ocr { get; set; } = new();

    /// <summary>版面/表格执行旋钮（Ai:Rag:Layout）；总开关见 <see cref="LayoutAnalysisEnabled"/></summary>
    public AiRagLayoutOptions Layout { get; set; } = new();

    /// <summary>关键词通道总开关：开启后在向量召回外叠加关键字召回，再与向量结果 RRF 融合</summary>
    public bool HybridSearchEnabled { get; set; } = true;

    /// <summary>关键词通道最多返回的分段数（进入 RRF 前）；不得超过 <see cref="MaxRetrievalCandidates"/></summary>
    public int HybridSearchCandidateLimit { get; set; } = 20;

    /// <summary>关键词通道实现：Auto（默认）/ Like / SqliteFts / PostgresTrigram；不可用时自动回退 LIKE</summary>
    public string HybridSearchMode { get; set; } = HybridSearchModeAuto;

    public const string HybridSearchModeAuto = "Auto";
    public const string HybridSearchModeLike = "Like";
    public const string HybridSearchModeSqliteFts = "SqliteFts";
    public const string HybridSearchModePostgresTrigram = "PostgresTrigram";

    /// <summary>
    /// 全文索引单次查询使用的检索词上限：超出部分按批 OR 并合并去重，避免长查询只用了前几个词。
    /// 合法区间 1~32，默认 8（pg_trgm 单批 OR 分支不宜过多，实际分批由方言内部控制）。
    /// </summary>
    public int HybridSearchTermLimit { get; set; } = 8;

    /// <summary>
    /// LIKE 回退路径单次查询超时（秒）：超时按零命中处理并计数告警，避免慢查询拖垮整轮检索；
    /// 0 表示不限时长。默认 5 秒。
    /// </summary>
    public int HybridSearchLikeFallbackTimeoutSeconds { get; set; } = 5;

    /// <summary>把配置值归一化为四个受支持模式之一；未知值按 Auto 处理</summary>
    public static string NormalizeHybridSearchMode(string? mode)
        => string.Equals(mode, HybridSearchModeLike, StringComparison.OrdinalIgnoreCase)
            ? HybridSearchModeLike
            : string.Equals(mode, HybridSearchModeSqliteFts, StringComparison.OrdinalIgnoreCase)
                ? HybridSearchModeSqliteFts
                : string.Equals(mode, HybridSearchModePostgresTrigram, StringComparison.OrdinalIgnoreCase)
                    ? HybridSearchModePostgresTrigram
                    : HybridSearchModeAuto;

    /// <summary>跨通道融合算法：WeightedSum（默认，归一化分加权求和）/ Rrf（名次融合）/ Knn（两段式精确余弦融合）</summary>
    public string FusionMode { get; set; } = FusionModeWeightedSum;

    public const string FusionModeWeightedSum = "WeightedSum";
    public const string FusionModeRrf = "Rrf";
    public const string FusionModeKnn = "Knn";

    /// <summary>把配置值归一化为三种融合算法之一；未知值按 WeightedSum 处理</summary>
    public static string NormalizeFusionMode(string? mode)
        => string.Equals(mode, FusionModeRrf, StringComparison.OrdinalIgnoreCase)
            ? FusionModeRrf
            : string.Equals(mode, FusionModeKnn, StringComparison.OrdinalIgnoreCase)
                ? FusionModeKnn
                : FusionModeWeightedSum;

    /// <summary>加权融合向量相似度权重 vw（0~1）：sim=(1-vw)·关键词分+vw·向量分</summary>
    public double VectorSimilarityWeight { get; set; } = 0.3;

    /// <summary>结果重排总开关：关闭后忽略智能体选择的 Rerank 模型</summary>
    public bool RerankEnabled { get; set; } = true;

    /// <summary>送入 Rerank 的候选数（大于 TopK）；不得超过 <see cref="MaxRetrievalCandidates"/></summary>
    public int RerankCandidateLimit { get; set; } = 20;

    public int RerankMaxCharsPerDocument { get; set; } = 1500;

    /// <summary>送排候选总量上限（字符）：预算用尽停止追加，未入选候选按融合分数兜底排序</summary>
    public int RerankMaxTotalChars { get; set; } = 20000;

    /// <summary>库级 rank feature 加分口径：最终分 = 融合分 + TagWeight·标签相似度 + TsimWeight·关键词IDF分 + 块重要度</summary>
    public AiRagRankFeatureOptions RankFeature { get; set; } = new();

    /// <summary>关键词通道 IDF/tsim 打分口径（Ai:Rag:KeywordScoring）</summary>
    public AiRagKeywordScoringOptions KeywordScoring { get; set; } = new();

    public int IndexBatchSize { get; set; } = 10;
    public int IndexLeaseMinutes { get; set; } = 5;
    public int MaxIndexAttempts { get; set; } = 3;
    public int VectorSyncLeaseMinutes { get; set; } = 2;
    public int VectorSyncBatchSize { get; set; } = 20;
    public int VectorSyncRetrySeconds { get; set; } = 30;
    public int VectorDeleteRetentionMinutes { get; set; } = 10;

    /// <summary>知识编译底座（Ai:Rag:Compile）：结构树/页索引/Wiki 与图谱抽取护栏</summary>
    public AiRagCompileOptions Compile { get; set; } = new();

    /// <summary>结构导航工具护栏（Ai:Rag:Navigate）</summary>
    public AiRagNavigateOptions Navigate { get; set; } = new();

    /// <summary>检索候选判官护栏（Ai:Rag:Judge）</summary>
    public AiRagJudgeOptions Judge { get; set; } = new();

    /// <summary>判定头选路（Ai:Rag:Judge:Head）：本地 / 远程外置 / 关闭，唯一装配点按此选实现</summary>
    public AiRagJudgeHeadOptions Head { get; set; } = new();

    /// <summary>引用审计护栏（Ai:Rag:CitationAudit）：对模型引用的支撑句回原文定位核验；默认开启、warn 档</summary>
    public AiRagCitationAuditOptions CitationAudit { get; set; } = new();
}

/// <summary>
/// 引用审计护栏（Ai:Rag:CitationAudit；须登记 config.manifest.json）：
/// 对答案中每个 [k] 取绑定源片段正文，定位引用附近支撑句并核验是否在原文出现；
/// warn 只标记不篡改，strict 在模型下发前把未核实引用降级为纯文本（保留计数、绝不伪造已核实）。
/// </summary>
public sealed class AiRagCitationAuditOptions
{
    /// <summary>总开关；关闭后不做引用审计（warn/strict 均不生效）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>处理档位：warn（默认，保留全部引用并内部标记）/ strict（未核实引用降级纯文本）</summary>
    public string Mode { get; set; } = CitationAuditModeWarn;

    public const string CitationAuditModeWarn = "warn";
    public const string CitationAuditModeStrict = "strict";

    /// <summary>
    /// 支撑句定位阈值（0~1）：支撑句经归一化后按「原文包含」或「词项覆盖率」双判据核验，
    /// 覆盖率低于该值即判未核实；默认 0.6（R-3：先 warn 观测误报率再考虑 strict）。
    /// </summary>
    public double MinSnippetOverlap { get; set; } = 0.6;

    /// <summary>把配置值归一化为两种档位之一；未知值按 warn 处理</summary>
    public static string NormalizeMode(string? mode)
        => string.Equals(mode, CitationAuditModeStrict, StringComparison.OrdinalIgnoreCase)
            ? CitationAuditModeStrict
            : CitationAuditModeWarn;

    public string? GetValidationError()
    {
        if (!string.Equals(Mode, CitationAuditModeWarn, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Mode, CitationAuditModeStrict, StringComparison.OrdinalIgnoreCase))
        {
            return "Ai:Rag:CitationAudit:Mode 仅支持 warn 或 strict";
        }
        return !double.IsFinite(MinSnippetOverlap) || MinSnippetOverlap is < 0 or > 1
            ? "Ai:Rag:CitationAudit:MinSnippetOverlap 必须在 0~1 之间"
            : null;
    }
}

/// <summary>知识编译底座护栏（Ai:Rag:Compile）。</summary>
public sealed class AiRagCompileOptions
{
    /// <summary>编译总开关（Tree/PageIndex/Wiki）；关闭后不写产物、状态置 Skipped。默认关闭，按库显式开启。</summary>
    public bool Enabled { get; set; }

    /// <summary>Wiki 摘要总开关；关闭后只产出结构树与页索引，不调用模型。</summary>
    public bool WikiSummaryEnabled { get; set; } = true;

    /// <summary>图谱实体关系抽取全局默认（按库可覆盖，默认关闭）。</summary>
    public bool GraphEnabled { get; set; }

    /// <summary>本体断言抽取全局默认（按库可覆盖，默认关闭）。</summary>
    public bool OntologyEnabled { get; set; }

    /// <summary>单文档实体抽取上限（防爆）。</summary>
    public int MaxEntitiesPerDoc { get; set; } = 200;

    /// <summary>单文档关系抽取上限（防爆）。</summary>
    public int MaxRelationsPerDoc { get; set; } = 1_000;

    /// <summary>是否由本宿主启动编译派发循环；默认关闭，执行端宿主显式开启。</summary>
    public bool DispatchEnabled { get; set; }

    /// <summary>进程内并发消费槽位数；跨实例总并发按实例数乘算。</summary>
    public int WorkerConcurrency { get; set; } = 2;

    /// <summary>无唤醒信号时的兜底轮询间隔（秒）。</summary>
    public int PollIntervalSeconds { get; set; } = 2;

    /// <summary>单次执行租约时长（秒）；过期后由其它实例回收重领。</summary>
    public int LeaseSeconds { get; set; } = 300;

    /// <summary>单文档最大尝试次数；达到上限落 failed/retry_exhausted。</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>可重试失败的基础退避秒数。</summary>
    public int BaseRetryDelaySeconds { get; set; } = 15;

    public AiRagCompileClaimOptions Claims { get; set; } = new();

    public AiRagCompileGraphMergeOptions GraphMerge { get; set; } = new();

    public AiRagCompileCacheOptions Cache { get; set; } = new();

    /// <summary>调度与退避数值范围校验；由配置一致性规则统一调用。</summary>
    public string? GetValidationError()
    {
        if (WorkerConcurrency is < 1 or > 16)
        {
            return "Ai:Rag:Compile:WorkerConcurrency 必须在 1~16 之间";
        }
        if (PollIntervalSeconds is < 1 or > 60)
        {
            return "Ai:Rag:Compile:PollIntervalSeconds 必须在 1~60 之间";
        }
        if (LeaseSeconds is < 60 or > 3_600)
        {
            return "Ai:Rag:Compile:LeaseSeconds 必须在 60~3600 之间";
        }
        if (MaxAttempts is < 1 or > 20)
        {
            return "Ai:Rag:Compile:MaxAttempts 必须在 1~20 之间";
        }
        return BaseRetryDelaySeconds is < 1 or > 300
            ? "Ai:Rag:Compile:BaseRetryDelaySeconds 必须在 1~300 之间"
            : null;
    }
}

/// <summary>Claim 编译与证据门护栏（Ai:Rag:Compile:Claims）。</summary>
public sealed class AiRagCompileClaimOptions
{
    public const string EvidenceGateSoft = "soft";
    public const string EvidenceGateHard = "hard";

    public bool Enabled { get; set; } = true;

    public int MaxClaimsPerDoc { get; set; } = 300;

    public int PerChunk { get; set; } = 12;

    public int BatchSize { get; set; } = 4;

    public string EvidenceGate { get; set; } = EvidenceGateSoft;

    public int MaxQuoteChars { get; set; } = 512;

    public string? GetValidationError()
    {
        if (MaxClaimsPerDoc is < 1 or > 2000 || PerChunk is < 1 or > 32 || BatchSize is < 1 or > 16)
        {
            return "Ai:Rag:Compile:Claims 的 MaxClaimsPerDoc(1~2000)、PerChunk(1~32)、BatchSize(1~16) 越界";
        }
        if (!string.Equals(EvidenceGate, EvidenceGateSoft, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(EvidenceGate, EvidenceGateHard, StringComparison.OrdinalIgnoreCase))
        {
            return "Ai:Rag:Compile:Claims:EvidenceGate 仅支持 soft 或 hard";
        }
        return MaxQuoteChars is < 64 or > 1024
            ? "Ai:Rag:Compile:Claims:MaxQuoteChars 必须在 64~1024 之间"
            : null;
    }
}

/// <summary>图谱实体语义合并护栏（Ai:Rag:Compile:GraphMerge）。</summary>
public sealed class AiRagCompileGraphMergeOptions
{
    public bool Enabled { get; set; } = true;

    public double CandidateThreshold { get; set; } = 0.65;

    public double BatchWindowUsage { get; set; } = 0.2;

    public string? GetValidationError()
    {
        if (!double.IsFinite(CandidateThreshold) || CandidateThreshold is < 0 or > 1)
        {
            return "Ai:Rag:Compile:GraphMerge:CandidateThreshold 必须在 0~1 之间";
        }
        if (!double.IsFinite(BatchWindowUsage) || BatchWindowUsage is < 0.05 or > 0.5)
        {
            return "Ai:Rag:Compile:GraphMerge:BatchWindowUsage 必须在 0.05~0.5 之间";
        }
        return null;
    }
}

/// <summary>编译 LLM 缓存护栏（Ai:Rag:Compile:Cache）。</summary>
public sealed class AiRagCompileCacheOptions
{
    public bool Enabled { get; set; } = true;

    public int TtlDays { get; set; } = 30;

    public string? GetValidationError()
        => TtlDays is < 1 or > 365 ? "Ai:Rag:Compile:Cache:TtlDays 必须在 1~365 之间" : null;
}

/// <summary>Agentic 深度档位预算表（Ai:Rag:Agentic:DepthBudgets）。</summary>
public sealed class AiRagAgenticDepthBudgets
{
    public AiAgenticDepthBudgetOptions Low { get; set; } = new()
    {
        MaxRounds = 4, MaxModelSteps = 10, MaxToolCalls = 30, WallClockSeconds = 60, MaxRetrievedChars = 32_000
    };

    public AiAgenticDepthBudgetOptions Medium { get; set; } = new()
    {
        MaxRounds = 8, MaxModelSteps = 20, MaxToolCalls = 60, WallClockSeconds = 120, MaxRetrievedChars = 64_000
    };

    public AiAgenticDepthBudgetOptions High { get; set; } = new()
    {
        MaxRounds = 16, MaxModelSteps = 40, MaxToolCalls = 120, WallClockSeconds = 300, MaxRetrievedChars = 160_000
    };
}

/// <summary>单个深度档位的五维预算。</summary>
public sealed class AiAgenticDepthBudgetOptions
{
    public int MaxRounds { get; set; }

    public int MaxModelSteps { get; set; }

    public int MaxToolCalls { get; set; }

    public int WallClockSeconds { get; set; }

    public int MaxRetrievedChars { get; set; }
}

/// <summary>Agentic 检索预算与证据治理护栏（Ai:Rag:Agentic）。</summary>
public sealed class AiRagAgenticOptions
{
    public AiRagAgenticDepthBudgets DepthBudgets { get; set; } = new();

    public int MaxRounds { get; set; } = 16;

    public int MaxModelSteps { get; set; } = 40;

    public int MaxToolCalls { get; set; } = 120;

    public int MaxWallClockSeconds { get; set; } = 300;

    public int MaxRetrievedChars { get; set; } = 160_000;

    public bool ForcedFirstRetrieval { get; set; } = true;

    public int MaxSameCall { get; set; } = 2;

    public int StallThreshold { get; set; } = 2;

    public bool CompiledProbeEnabled { get; set; }

    public int ProbeMinClaims { get; set; } = 3;

    /// <summary>编译证据探测独立超时秒数（内部默认，纯默认项不落配置文件）</summary>
    public int ProbeTimeoutSeconds { get; set; } = 15;

    public string? GetValidationError()
    {
        if (MaxRounds is < 1 or > 16 || MaxModelSteps is < 1 or > 40 || MaxToolCalls is < 1 or > 120
            || MaxWallClockSeconds is < 1 or > 300 || MaxRetrievedChars is < 1 or > 160_000)
        {
            return "Ai:Rag:Agentic 全局硬上限越界（不得超过 MaxRounds=16、MaxModelSteps=40、MaxToolCalls=120、MaxWallClockSeconds=300、MaxRetrievedChars=160000）";
        }
        foreach (var (name, budget) in new[]
        {
            ("Low", DepthBudgets.Low), ("Medium", DepthBudgets.Medium), ("High", DepthBudgets.High)
        })
        {
            if (budget.MaxRounds < 1 || budget.MaxModelSteps < 1 || budget.MaxToolCalls < 1
                || budget.WallClockSeconds < 1 || budget.MaxRetrievedChars < 1
                || budget.MaxRounds > MaxRounds || budget.MaxModelSteps > MaxModelSteps
                || budget.MaxToolCalls > MaxToolCalls || budget.WallClockSeconds > MaxWallClockSeconds
                || budget.MaxRetrievedChars > MaxRetrievedChars)
            {
                return $"Ai:Rag:Agentic:DepthBudgets:{name} 各维必须为正数且不得超过全局硬上限";
            }
        }
        if (MaxSameCall is < 1 or > 10 || StallThreshold is < 1 or > 10)
        {
            return "Ai:Rag:Agentic:MaxSameCall 与 StallThreshold 必须在 1~10 之间";
        }
        if (ProbeMinClaims is < 1 or > 50 || ProbeTimeoutSeconds is < 1 or > 120)
        {
            return "Ai:Rag:Agentic:ProbeMinClaims 必须在 1~50 之间且 ProbeTimeoutSeconds 在 1~120 之间";
        }
        return null;
    }
}

/// <summary>结构导航工具护栏（Ai:Rag:Navigate）：下钻深度与单次节点数收敛。</summary>
public sealed class AiRagNavigateOptions
{
    /// <summary>单次下钻最大层数（1~3）。</summary>
    public int MaxDepth { get; set; } = 3;

    /// <summary>单次返回节点数上限，超出时给出 nextPath 提示继续下钻。</summary>
    public int MaxNodesPerCall { get; set; } = 50;
}

/// <summary>检索候选相关性判官护栏（Ai:Rag:Judge）。</summary>
public sealed class AiRagJudgeOptions
{
    /// <summary>判官总开关；关闭时候选全部保留。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>保留阈值（0~1）；低于该分数的候选被过滤。</summary>
    public double Threshold { get; set; } = 0.3;

    /// <summary>单文档候选并发打分上限（1~8）。</summary>
    public int MaxConcurrent { get; set; } = 4;

    /// <summary>判官模型键；为空取默认聊天模型。</summary>
    public string? ModelKey { get; set; }

    /// <summary>单次打分调用的独立超时（秒，1~60）。</summary>
    public int TimeoutSeconds { get; set; } = 5;

    /// <summary>单次调用纳入打分的最大候选数；超出按批切分并行处理。</summary>
    public int MaxCandidatesPerCall { get; set; } = 20;

    /// <summary>连续失败达到该次数即熔断，期间直接走「全部保留」降级。</summary>
    public int BreakerFailureThreshold { get; set; } = 3;

    /// <summary>熔断开启时长（秒），到期后放行一次试探调用。</summary>
    public int BreakerRecoverySeconds { get; set; } = 30;

    /// <summary>结果集头部直接保留且不占批次索引的候选条数（0~50，0 表示全判）。</summary>
    public int KeepTopN { get; set; } = 3;

    /// <summary>search_knowledge 与 grep_chunks 的 intent 入参是否必填；关闭时回退当前问题/实体词。</summary>
    public bool IntentRequired { get; set; } = true;
}

/// <summary>
/// 判定头选路护栏（Ai:Rag:Judge:Head）：
/// <para><c>local</c>（默认）复用本地模型判定语义；<c>remote</c> 走外置 HTTP 判定服务；<c>off</c> 全量保留、零调用零用量。</para>
/// <para><c>Endpoint</c> 仅 remote 必填且必须是绝对 http/https；<c>ApiKeySecretRef</c> 只放部署注入的密钥引用，禁止明文入库。</para>
/// </summary>
public sealed class AiRagJudgeHeadOptions
{
    /// <summary>选路模式；非法值启动期拒绝（未知值不会被静默当成 local）。</summary>
    public string Mode { get; set; } = "local";

    /// <summary>外置判定头地址；remote 模式必填，必须为绝对 http/https URL。</summary>
    public string? Endpoint { get; set; }

    /// <summary>远程判定超时（毫秒，500~60000）。</summary>
    public int TimeoutMs { get; set; } = 8_000;

    /// <summary>部署注入的鉴权密钥引用（如 <c>secret:ai-judge-head</c>）；不得填写明文密钥。</summary>
    public string? ApiKeySecretRef { get; set; }

    /// <summary>校验失败返回原因；合法返回 null。</summary>
    public string? GetValidationError()
    {
        var raw = Mode?.Trim();
        if (!string.Equals(raw, AiDecisionHeadModes.Local, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(raw, AiDecisionHeadModes.Remote, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(raw, AiDecisionHeadModes.Off, StringComparison.OrdinalIgnoreCase))
        {
            return "Ai:Rag:Judge:Head:Mode 仅支持 local、remote、off";
        }

        var mode = AiDecisionHeadModes.NormalizeMode(raw);
        if (mode == AiDecisionHeadModes.Remote)
        {
            if (string.IsNullOrWhiteSpace(Endpoint)
                || !Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https"))
            {
                return "Ai:Rag:Judge:Head:Endpoint 在 remote 模式下必须为绝对 http/https 地址（缺失即拒绝该模式）";
            }
        }

        if (TimeoutMs is < 500 or > 60_000)
        {
            return "Ai:Rag:Judge:Head:TimeoutMs 必须在 500~60000 之间";
        }

        // 密钥引用不是明文密钥：允许任意非空白短引用，但拒绝夹带换行/控制符的伪密钥。
        if (!string.IsNullOrWhiteSpace(ApiKeySecretRef) && ApiKeySecretRef.Length > 512)
        {
            return "Ai:Rag:Judge:Head:ApiKeySecretRef 过长（应填写部署注入的密钥引用，而非明文密钥）";
        }

        return null;
    }
}

/// <summary>rank feature 加分权重（查询期参数，不进入索引 digest）</summary>
public sealed class AiRagRankFeatureOptions
{
    /// <summary>标签相似度乘数；标签来自元数据 schema 的 important 字段</summary>
    public double TagWeight { get; set; } = 10;

    /// <summary>文档首页块加分</summary>
    public double FirstPageWeight { get; set; } = 0.5;

    /// <summary>带标题（章节面包屑）块加分</summary>
    public double HeadingWeight { get; set; } = 0.3;

    /// <summary>QA 块（带生成问题）加分</summary>
    public double QuestionBlockWeight { get; set; } = 0.3;

    /// <summary>关键词 IDF 相似度（tsim）乘数；与标签分、块重要度共用同一条加性提权链</summary>
    public double TsimWeight { get; set; } = 1.0;
}

/// <summary>
/// 关键词通道 IDF/tsim 打分护栏（Ai:Rag:KeywordScoring）。
/// <para>
/// tsim 为唯一由 <c>IAiKeywordScorer</c> 产出的词法相似度，作为加性项进入 rank feature；
/// 关键词原始计数分仍由 <c>AiKnowledgeKeywordSearch.Rank</c> 独立产出，二者不得混用。
/// </para>
/// </summary>
public sealed class AiRagKeywordScoringOptions
{
    /// <summary>IDF/tsim 打分总开关；关闭后关键词通道只保留原始计数分。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>参与 IDF 统计的最大可见块数；超过该规模时跳过 df 统计（各词项 IDF 退化为同值，仅影响区分度不影响可用性）。</summary>
    public int MaxStatisticsChunks { get; set; } = 50_000;

    /// <summary>关键词/问题字段相对正文的命中权重。</summary>
    public double KeywordFieldWeight { get; set; } = 0.8;

    /// <summary>查询期同义词组，每组以英文逗号分隔（如 <c>汽车,轿车,车载</c>）；命中任一词即视同命中整组。</summary>
    public IReadOnlyList<string> SynonymGroups { get; set; } = [];

    /// <summary>查询期简繁归一：把繁体字形映射为简体后再切词与匹配。</summary>
    public bool NormalizeTraditionalChinese { get; set; } = true;
}

/// <summary>向量存储配置；外部连接信息仅由部署注入</summary>
public sealed class AiVectorStoreOptions
{
    /// <summary>MaxSearchResults 的默认值与兜底上限；适配器静态方法在未显式传入时使用。</summary>
    public const int MaxSearchResultsDefault = 2000;

    public const string BuiltIn = "BuiltIn";
    public const string PgVector = "PgVector";
    public const string Qdrant = "Qdrant";

    public string Provider { get; set; } = BuiltIn;
    public string CollectionPrefix { get; set; } = "mudadmin_ai";
    public string PgVectorConnectionString { get; set; } = "";
    public string QdrantEndpoint { get; set; } = "";
    public string QdrantApiKey { get; set; } = "";

    /// <summary>BuiltIn 后端单知识库分段数硬上限；0 不限制。超限索引直接失败并给出切换指引</summary>
    public int BuiltInMaxChunks { get; set; } = 5000;

    /// <summary>
    /// 单次向量检索允许返回的最大条数（粗排池可配到 CoarseTopK）；各适配器统一按此上限截断，
    /// 禁止在适配器内写死更小的常数让粗排池失效。启动自检要求不小于 Rag:CoarseTopK。
    /// </summary>
    public int MaxSearchResults { get; set; } = 2000;

    public string? GetValidationError()
    {
        if (MaxSearchResults is < 1 or > 2000)
        {
            return "Ai:VectorStore:MaxSearchResults 必须在 1 到 2000 之间";
        }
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
/// OCR 执行旋钮：进程启动后固定，改配置需重启 Api/JobWorker。
/// 模型规格不在本节，仍取扁平键 Ai:Rag:OcrModelSize。
/// </summary>
public sealed class AiRagOcrOptions
{
    /// <summary>推理后端：Cpu/Auto/Vulkan/Metal；非法值由 ConfigConsistencyValidator 拒绝启动</summary>
    public string Backend { get; set; } = "Cpu";

    /// <summary>全局并发 OCR 调用上限（1..16），同时作为单文档页面 worker 数</summary>
    public int Concurrency { get; set; } = 2;

    /// <summary>CLS/REC 行并行数；0 = 组件默认 min(核数,4)</summary>
    public int LineWorkerCount { get; set; }

    /// <summary>det 卷积内部线程；0 = 组件自动（最高 8）</summary>
    public int DetIntraOpThreads { get; set; }

    /// <summary>裁剪/GPU 预处理 worker；0 = 组件自动</summary>
    public int PreprocessWorkerCount { get; set; }

    /// <summary>det 输入长边上限（32..4096）</summary>
    public int DetLimitSideLength { get; set; } = 960;

    /// <summary>det 框阈值（0..1）；显式设置后覆盖组件的模型感知默认</summary>
    public double DetBoxThreshold { get; set; } = 0.45;

    /// <summary>det 扩张比（1..3）</summary>
    public double DetUnclipRatio { get; set; } = 1.6;

    /// <summary>det 最大候选框（1..10000）</summary>
    public int DetMaxCandidates { get; set; } = 3000;

    /// <summary>同行宽批处理行数；0 = 不显式设置（CPU 逐行、GPU 自动 16）</summary>
    public int RecBatchLines { get; set; }

    /// <summary>像素空格恢复比例（0..10）；0 关闭</summary>
    public double SpaceGapRatio { get; set; }

    /// <summary>页级协作超时秒数（5..600）；只阻断阶段之间，不能抢占同步推理</summary>
    public int PageTimeoutSeconds { get; set; } = 60;

    /// <summary>低置信页判定阈值（0..1），仅诊断不影响内容</summary>
    public double LowConfidenceThreshold { get; set; } = 0.6;
}

/// <summary>
/// 版面/表格旋钮。版面总开关仍是扁平键 Ai:Rag:LayoutAnalysisEnabled。
/// </summary>
public sealed class AiRagLayoutOptions
{
    /// <summary>版面区域分数阈值（0..1）</summary>
    public double ScoreThreshold { get; set; } = 0.5;

    /// <summary>版面/表格分类/表格结构全局并发上限（1..4）</summary>
    public int Concurrency { get; set; } = 1;

    /// <summary>单页表格结构识别上限（超出降级为区域文本并记 table-limit）</summary>
    public int MaxTablesPerPage { get; set; } = 12;
}

/// <summary>
/// 对话附件护栏：附件字节不进会话库，只在装配本轮消息时按 ossId 读取；文本抽取有页数/字符上限。
/// </summary>
public sealed class AiAttachmentOptions
{
    /// <summary>是否允许上传附件（总开关；关闭时携带附件一律拒绝）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>单轮最大附件数</summary>
    public int MaxFiles { get; set; } = 5;

    /// <summary>单轮最大图片数（含在 MaxFiles 内）</summary>
    public int MaxImages { get; set; } = 4;

    /// <summary>单个附件最大字节数（文本/图片统一）</summary>
    public int MaxBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>单个文本附件抽取后最大字符数（超出截断并提示）</summary>
    public int MaxFileChars { get; set; } = 32000;

    /// <summary>全部文本附件合计最大字符数（超出时从最早的开始丢弃）</summary>
    public int MaxTotalChars { get; set; } = 64000;

    /// <summary>PDF 最多解析页数（防止超长文档拖垮请求）</summary>
    public int MaxPdfPages { get; set; } = 200;


    /// <summary>单文件 OCR 尝试页数上限（内嵌位图 + 整页渲染合计）；0 表示不做 OCR</summary>
    public int PdfOcrMaxPages { get; set; } = 30;

    /// <summary>单文件 OCR 时长预算（秒）；耗尽后剩余页计为不可读，不抛超时异常</summary>
    public int PdfOcrBudgetSeconds { get; set; } = 20;

    /// <summary>整页渲染分辨率（DPI）：150 时 A4 约 1240×1754，OCR 与视觉模型都够用</summary>
    public int PdfRenderDpi { get; set; } = 150;

    /// <summary>视觉兜底总开关：本地 OCR 仍无结果的页交由会话模型逐页转录</summary>
    public bool VisionFallbackEnabled { get; set; } = true;

    /// <summary>单文件送模型的页数上限</summary>
    public int VisionFallbackMaxPages { get; set; } = 4;

    /// <summary>是否要求用户先确认"内容将发送给第三方模型"（合规默认开启）</summary>
    public bool RequireConsent { get; set; } = true;
}

/// <summary>
/// 外部文档解析器连接参数（Ai:Rag:ExternalParser:*）。
/// URL 与令牌只由部署注入，不落共享配置文件；未装配对应服务时文档按本地档解析。
/// </summary>
public sealed class AiExternalParserOptions
{
    /// <summary>MinerU 服务地址；为空表示未启用该档位</summary>
    public string MinerUUrl { get; set; } = "";

    /// <summary>Docling 服务地址；为空表示未启用该档位</summary>
    public string DoclingUrl { get; set; } = "";

    /// <summary>调用令牌（仅部署注入 Ai__Rag__ExternalParser__ApiKey，不得进仓库）</summary>
    public string? ApiKey { get; set; }

    /// <summary>单次调用超时（秒）；超时按外部档失败回落本地引擎</summary>
    public int TimeoutSeconds { get; set; } = 120;
}
