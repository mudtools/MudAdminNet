namespace RuoYi.SharedKernel.Options;

/// <summary>
/// AI 配置（对应源 snail-ai 的模型配置，docs §5.8）：
/// 当前实现走 OpenAI 兼容的 /chat/completions，便于对接 OpenAI/DeepSeek/通义/本地推理；
/// 未启用（默认）时接口返回明确错误，不影响启动。
/// </summary>
public sealed class AiOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Ai";

    /// <summary>是否启用</summary>
    public bool Enabled { get; set; }

    /// <summary>API 基地址（如 https://api.deepseek.com/v1）</summary>
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";

    /// <summary>API Key（生产用环境变量/密钥服务注入，不落 appsettings）</summary>
    public string? ApiKey { get; set; }

    /// <summary>模型名（如 gpt-4o-mini / deepseek-chat）</summary>
    public string Model { get; set; } = "gpt-4o-mini";

    /// <summary>系统提示词（为空则不注入）</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>单次请求超时（秒）</summary>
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
        "你是若依系统的运维助手，回答要给出可执行步骤；需要实时信息时调用工具，不要臆造数据。";

    /// <summary>通用助手指令（不挂工具）</summary>
    public string GeneralPrompt { get; set; } =
        "你是若依系统的通用助手，回答简洁准确；涉及系统实时数据时提示用户改用运维类提问。";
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
