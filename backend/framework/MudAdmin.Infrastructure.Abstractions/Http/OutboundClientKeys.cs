namespace MudAdmin.Infrastructure.Abstractions.Http;

/// <summary>全部出站客户端键（单一事实来源；新增出口必须先在此登记）。</summary>
public static class OutboundClientKeys
{
    /// <summary>AI Web 搜索 / 抓取代端点</summary>
    public const string AiWebSearch = "mudadmin-ai-websearch";

    /// <summary>MCP Streamable HTTP / SSE 传输</summary>
    public const string McpClient = "mcp-client";

    /// <summary>重排模型网关（Cohere/Jina/TEI 兼容）</summary>
    public const string Rerank = "mudadmin-rerank";

    /// <summary>外部文档解析（MinerU/Docling/Unstructured）</summary>
    public const string ExternalParser = "mudadmin-external-parser";

    /// <summary>社交 OAuth 授权 / 令牌 / 用户信息</summary>
    public const string SocialAuth = "social";

    /// <summary>安装期 Qdrant 就绪探测</summary>
    public const string InstallProbe = "install-probe";

    /// <summary>短信厂商接口</summary>
    public const string Sms = "sms";

    /// <summary>FCM HTTP v1 推送</summary>
    public const string Fcm = "fcm";

    /// <summary>APNs 推送</summary>
    public const string Apns = "apns";

    /// <summary>工作流表单远程数据源</summary>
    public const string FormOptions = "workflow-form-options";

    /// <summary>Qdrant 向量库 REST</summary>
    public const string Qdrant = "AiQdrant";

    /// <summary>工作流自动化 HTTP 动作</summary>
    public const string WorkflowAutomation = "workflow-automation";

    /// <summary>工作流连接器出站</summary>
    public const string WorkflowConnector = "workflow-connector";

    /// <summary>AI 远程文件解析下载</summary>
    public const string AiRemoteFile = "mudadmin-ai-remote-file";

    /// <summary>OpenAI 兼容模型端点（聊天 / 嵌入）</summary>
    public const string AiModel = "mudadmin-ai-model";

    /// <summary>外置判定头（Ai:Rag:Judge:Head=remote）</summary>
    public const string AiDecisionHead = "mudadmin-ai-decision-head";
}
