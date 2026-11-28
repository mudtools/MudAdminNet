using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// AI 配置（<b>仅部署层</b>，docs/ai-config-remediation-plan.md §9.1）：
/// 模型清单（端点/密钥/上游模型名/模型级指令）保存在 <c>sys_ai_model</c> 表中由管理端维护，
/// 本类只保留"改文件 + 重启"才该变的部署层开关与护栏——总熔断、超时上限、上下文上限、编排策略、MCP。
/// </summary>
public sealed class AiOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Ai";

    /// <summary>单次请求超时的最小允许值（秒）：模型级超时不得低于它</summary>
    public const int MinTimeoutSeconds = 5;

    /// <summary>总开关/紧急熔断：与"存在启用模型"取 AND，关闭后对话直接拒绝</summary>
    public bool Enabled { get; set; }

    /// <summary>全局默认指令（模型级 <c>system_prompt</c> 为空时生效）</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>全局超时上限（秒）：模型级 <c>timeout_seconds</c> 取 min</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>上下文最大消息数（含 system；超出时保留最近 N 条）</summary>
    public int MaxMessages { get; set; } = 20;

    /// <summary>会话快照缓存 TTL（分钟）：AgentSession 序列化后存 Redis，过期即新会话</summary>
    public int SessionTtlMinutes { get; set; } = 120;

    /// <summary>MCP 端点是否允许匿名（仅联调；生产必须 false，走 Bearer JWT）</summary>
    public bool McpAllowAnonymous { get; set; }

    /// <summary>
    /// 外部 MCP 服务（把远端工具并入 Agent 的 ChatOptions.Tools）：
    /// 默认空数组 = 不连接任何外部 MCP；连接失败只告警，不影响本地对话。
    /// </summary>
    public List<AiMcpServerOptions> McpServers { get; set; } = [];

    /// <summary>
    /// 是否启用多智能体工作流（MAF Workflows）：规划 Agent → 回答 Agent（顺序编排）。
    /// 关闭（默认）时走单 Agent（更省一次模型调用）；开启后回复只取最终回答 Agent 的文本。
    /// </summary>
    public bool UseMultiAgent { get; set; }

    /// <summary>多智能体模式下「规划 Agent」的指令（把问题提炼为一句任务描述，不直接回答）</summary>
    public string PlannerPrompt { get; set; } =
        "你负责把用户问题提炼为一句可执行的任务描述，只输出这句描述，不要直接回答问题，不要使用工具。";

    /// <summary>
    /// 专家路由（**确定性**关键词路由，非 MAF Handoff）：按意图选择不同指令与工具集。
    /// 命中 <see cref="OpsKeywords"/> 走运维专家（挂工具），其余走通用助手（不挂工具，省 token）。
    /// 与 <see cref="UseMultiAgent"/> 互斥：两者同时开启时优先多智能体编排。
    /// </summary>
    public bool UseSpecialistRouting { get; set; }

    /// <summary>运维专家关键词（命中任一即路由到 ops）</summary>
    public string[] OpsKeywords { get; set; } =
        ["时间", "日期", "服务器", "系统", "用户", "权限", "日志", "部署", "缓存"];

    /// <summary>运维专家指令（挂全部工具）</summary>
    public string OpsPrompt { get; set; } =
        $"你是{BrandingConstants.ProductName} 系统的运维助手，回答要给出可执行步骤；需要实时信息时调用工具，不要臆造数据。";

    /// <summary>通用助手指令（不挂工具）</summary>
    public string GeneralPrompt { get; set; } =
        $"你是{BrandingConstants.ProductName} 系统的通用助手，回答简洁准确；涉及系统实时数据时提示用户改用运维类提问。";

    /// <summary>附件能力（配置节 <c>Ai:Attachment</c>；关闭后对话页不显示上传入口）</summary>
    public AiAttachmentOptions Attachment { get; set; } = new();

    /// <summary>知识索引与召回护栏</summary>
    public AiRagOptions Rag { get; set; } = new();

    /// <summary>部署级向量存储提供程序</summary>
    public AiVectorStoreOptions VectorStore { get; set; } = new();
}

/// <summary>知识库索引与检索护栏；所有上限在服务端强制执行</summary>
public sealed class AiRagOptions
{
    public int MaxDocumentBytes { get; set; } = 20 * 1024 * 1024;
    public int MaxDocumentChars { get; set; } = 200_000;
    public int MaxPdfPages { get; set; } = 300;
    public int ChunkTargetChars { get; set; } = 500;
    public int ChunkOverlapChars { get; set; } = 80;
    public int RetrievalTimeoutSeconds { get; set; } = 10;
    public int IndexBatchSize { get; set; } = 10;
    public int IndexLeaseMinutes { get; set; } = 5;
    public int MaxIndexAttempts { get; set; } = 3;
}

/// <summary>向量存储配置；M1 仅支持 BuiltIn，外部提供程序在适配器交付前拒绝启动</summary>
public sealed class AiVectorStoreOptions
{
    public const string BuiltIn = "BuiltIn";
    public const string PgVector = "PgVector";
    public const string Qdrant = "Qdrant";
    public const string Chroma = "Chroma";

    public string Provider { get; set; } = BuiltIn;
    public string CollectionPrefix { get; set; } = "mudadmin_ai";
}

/// <summary>
/// 对话附件护栏（docs/ai-assistant-remediation-plan.md ADR-08）：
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

    /// <summary>是否要求用户先确认"内容将发送给第三方模型"（合规默认开启）</summary>
    public bool RequireConsent { get; set; } = true;
}

/// <summary>外部 MCP 服务配置（Streamable HTTP 客户端）</summary>
public sealed class AiMcpServerOptions
{
    /// <summary>服务名称（用于日志与工具来源标识）</summary>
    public string Name { get; set; } = "external";

    /// <summary>MCP 端点（如 https://mcp.example.com/mcp）</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>附加请求头（如 Authorization Bearer）</summary>
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
