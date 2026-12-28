using System.Globalization;
using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Application.System.AiAsset.Projection;

/// <summary>
/// 配置 → 初始编排图投影：纯转换，不读写存储、不触发运行。
/// 产物必须能被编排模块编译器接受；未映射字段统一进入 warnings，禁止静默丢弃。
/// </summary>
internal static class AiWorkflowProjector
{
    private const string BeginNodeId = "begin";

    private const string RetrievalNodeId = "retrieve";

    private const string AgentNodeId = "agent";

    private const string MessageNodeId = "message";

    public static AiWorkflowProjectionResult Project(
        AiAgentPromptSnapshot prompt,
        AiAgentDraftConfig config,
        IReadOnlyList<long> knowledgeIds,
        IReadOnlyList<long> subAgentIds,
        IReadOnlyList<long> skillVersionIds,
        bool promptVersionStale)
    {
        var warnings = new List<AiWorkflowProjectionWarning>();
        if (promptVersionStale)
        {
            warnings.Add(new AiWorkflowProjectionWarning(
                "prompt.version",
                $"提示词已更新到 v{prompt.Version}，当前草稿锁定的是旧版本；初始图将使用最新正文",
                "请在「运行配置」重新选择最新提示词版本并保存草稿"));
        }

        var nodes = new List<AiWorkflowNode>
        {
            new(BeginNodeId, AiNodeTypes.Begin, "开始")
        };
        var edges = new List<AiWorkflowEdge>();
        var layout = new Dictionary<string, AiWorkflowLayoutItem>(StringComparer.Ordinal)
        {
            [BeginNodeId] = new AiWorkflowLayoutItem(0, 40)
        };

        var knowledge = config.Knowledge;
        var retrievalEnabled = (knowledge?.RecallEnabled ?? true) && knowledgeIds.Count > 0;
        if (retrievalEnabled)
        {
            var retrievalParams = new Dictionary<string, object?>
            {
                ["knowledgeIds"] = knowledgeIds.Select(static id => id.ToString(CultureInfo.InvariantCulture)).ToArray(),
                ["queryTemplate"] = "{{sys.query}}",
                ["topK"] = knowledge!.TopK,
                ["threshold"] = knowledge.Threshold,
                ["rerankModelKey"] = string.IsNullOrWhiteSpace(knowledge.RerankModelKey)
                    ? null
                    : knowledge.RerankModelKey
            };
            nodes.Add(new AiWorkflowNode(RetrievalNodeId, AiNodeTypes.Retrieval, "知识检索",
                SerializeParams(retrievalParams)));
            layout[RetrievalNodeId] = new AiWorkflowLayoutItem(260, 40);
        }

        nodes.Add(new AiWorkflowNode(AgentNodeId, AiNodeTypes.Agent, "智能体",
            SerializeParams(BuildAgentParams(prompt, config, subAgentIds))));
        layout[AgentNodeId] = new AiWorkflowLayoutItem(retrievalEnabled ? 520 : 260, 40);

        nodes.Add(new AiWorkflowNode(MessageNodeId, AiNodeTypes.Message, "消息输出",
            SerializeParams(new Dictionary<string, object?>
            {
                ["template"] = $"{{{{{AgentNodeId}.content}}}}",
                ["terminal"] = true,
                ["grounding"] = retrievalEnabled
            })));
        layout[MessageNodeId] = new AiWorkflowLayoutItem(780, 40);

        edges.Add(new AiWorkflowEdge(BeginNodeId, retrievalEnabled ? RetrievalNodeId : AgentNodeId,
            AiEdgeKinds.Sequential));
        if (retrievalEnabled)
        {
            edges.Add(new AiWorkflowEdge(RetrievalNodeId, AgentNodeId, AiEdgeKinds.Sequential));
        }

        edges.Add(new AiWorkflowEdge(AgentNodeId, MessageNodeId, AiEdgeKinds.Sequential));

        CollectWarnings(config, skillVersionIds, warnings);

        var dsl = new AiWorkflowDsl(
            AiWorkflowDsl.SupportedSchemaVersion,
            nodes,
            edges,
            Variables: null,
            Layout: layout);
        return new AiWorkflowProjectionResult(dsl, warnings);
    }

    private static Dictionary<string, object?> BuildAgentParams(
        AiAgentPromptSnapshot prompt,
        AiAgentDraftConfig config,
        IReadOnlyList<long> subAgentIds)
    {
        var parameters = config.Parameters ?? new AiAgentModelParameters();
        var toolNames = config.Skills?.ToolNames?.Where(static name => !string.IsNullOrWhiteSpace(name)).ToArray();
        var mcpServerIds = ParseLongIds(config.Skills?.McpServerIds);
        return new Dictionary<string, object?>
        {
            ["modelKey"] = config.ModelKey,
            ["systemInstruction"] = prompt.Content,
            ["toolMode"] = AiNodeToolModes.Whitelist,
            ["toolNames"] = toolNames ?? [],
            ["mcpServerIds"] = mcpServerIds.Length > 0
                ? mcpServerIds.Select(static id => id.ToString(CultureInfo.InvariantCulture)).ToArray()
                : null,
            ["subAgentIds"] = subAgentIds.Count > 0
                ? subAgentIds.Where(static id => id > 0)
                    .Select(static id => id.ToString(CultureInfo.InvariantCulture)).ToArray()
                : null,
            ["temperature"] = parameters.Temperature,
            ["topP"] = parameters.TopP,
            ["maxOutputTokens"] = parameters.MaxOutputTokens,
            ["reasoningEffort"] = string.IsNullOrWhiteSpace(parameters.ReasoningEffort)
                ? null
                : parameters.ReasoningEffort,
            ["reasoningOutput"] = string.IsNullOrWhiteSpace(parameters.ReasoningOutput)
                ? null
                : parameters.ReasoningOutput
        };
    }

    private static void CollectWarnings(AiAgentDraftConfig config,
        IReadOnlyList<long> skillVersionIds, List<AiWorkflowProjectionWarning> warnings)
    {
        if (skillVersionIds.Count > 0)
        {
            warnings.Add(new AiWorkflowProjectionWarning(
                "skills.skillVersionIds",
                "编排节点暂不支持技能版本引用，已配置的技能不会自动注入到图中的智能体节点",
                "请在节点中改用工具/MCP 服务，或等待节点能力对齐后补齐"));
        }

        var knowledge = config.Knowledge;
        if (knowledge is null)
        {
            return;
        }

        if (knowledge.StrictNoHit)
        {
            warnings.Add(new AiWorkflowProjectionWarning(
                "knowledge.strictNoHit",
                "编排图不支持「严格无命中直接兜底回复」，该开关不会生效",
                "请在检索节点后增加条件分支：未命中时走消息输出节点"));
        }

        if (!string.IsNullOrWhiteSpace(knowledge.NoHitReply))
        {
            warnings.Add(new AiWorkflowProjectionWarning(
                "knowledge.noHitReply",
                "未命中兜底话术不会自动带入编排图",
                "请在条件分支的未命中分支中配置消息输出节点文案"));
        }

        if (string.Equals(knowledge.RetrievalMode, AiRetrievalModes.Agentic, StringComparison.Ordinal))
        {
            warnings.Add(new AiWorkflowProjectionWarning(
                "knowledge.retrievalMode",
                "编排图的知识检索节点固定走预注入检索，Agentic 多步检索模式不会生效",
                "如需模型自主多步检索，请在图中改用检索工具节点"));
        }
    }

    private static JsonElement SerializeParams(Dictionary<string, object?> parameters)
    {
        // 节点参数 schema 对非空字段不接受 null：未配置项直接省略，由节点缺省口径兜底
        var filtered = parameters
            .Where(static pair => pair.Value is not null)
            .ToDictionary(static pair => pair.Key, static pair => pair.Value);
        return JsonSerializer.SerializeToElement(filtered, JsonDefaults.Web);
    }

    private static long[] ParseLongIds(IReadOnlyList<string>? values)
    {
        if (values is null || values.Count == 0)
        {
            return [];
        }

        var result = new List<long>(values.Count);
        foreach (var value in values)
        {
            if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
            {
                result.Add(id);
            }
        }

        return result.ToArray();
    }
}
