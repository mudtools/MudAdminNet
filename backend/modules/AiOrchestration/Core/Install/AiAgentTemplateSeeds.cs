using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Install;

/// <summary>
/// 内置智能体模板目录：九套 graph 编排模板的唯一事实来源（DSL 与版本快照配置）。
/// 模板行 ID 固定，随版本升级由种子幂等同步；模板只用于套用为草稿，本身不参与运行。
/// 各模板声明按域拆在同目录协作类型中，本类型只保留目录顺序与 DSL 构造辅助。
/// </summary>
public static class AiAgentTemplateSeeds
{
    /// <summary>模板行主键段起点（sys_ai_agent_template.id，模块自有行，不占用菜单/字典段）。</summary>
    public const long TemplateIdSeed = 1762600000000000001L;

    /// <summary>
    /// 知识库占位字符串：本模块不内置知识库，套用为草稿时由 <c>AiAgentTemplateApplier</c> 替换为真实知识库 ID 字符串；
    /// 未替换时草稿可通过结构编译，发布体检按知识库不存在阻断发布。
    /// </summary>
    public const string PlaceholderKnowledgeIdText = "0";

    /// <summary>全部内置模板，顺序即管理端列表展示顺序。</summary>
    public static IReadOnlyList<AiAgentTemplateSeed> All =>
    [
        AiAgentTemplateResearchSeeds.DeepResearch(),
        AiAgentTemplateResearchSeeds.StructuredExtract(),
        AiAgentTemplateResearchSeeds.ReportWriter(),
        AiAgentTemplateResearchSeeds.ServiceTicket(),
        AiAgentTemplateDataSeeds.Text2Sql(),
        AiAgentTemplateDataSeeds.WebResearch(),
        AiAgentTemplateDataSeeds.DataAnalyst(),
        AiAgentTemplateDataSeeds.BatchAnalysis(),
        AiAgentTemplateDataSeeds.AgenticQa()
    ];

    internal static AiAgentDraftConfig Draft(AiWorkflowDsl workflow) => new(
        Mode: AiAgentModes.SingleAgent,
        ModelKey: AiBuiltInAgent.DefaultModelKey,
        Prompt: new AiAgentPromptReference(AiBuiltInAgent.SystemAssistantPromptKey),
        OrchestrationMode: AiOrchestrationModes.Graph,
        Workflow: workflow);

    internal static AiWorkflowDsl Dsl(AiWorkflowNode[] nodes, AiWorkflowEdge[] edges)
        => new(AiWorkflowDsl.SupportedSchemaVersion, nodes, edges);

    internal static AiWorkflowNode Node(string nodeId, string type, string name, object? parameters = null,
        string? parentId = null)
        => new(nodeId, type, name,
            parameters is null ? null : JsonSerializer.SerializeToElement(parameters, JsonDefaults.Web),
            ParentId: parentId);

    internal static AiWorkflowEdge Seq(string from, string to) => new(from, to, AiEdgeKinds.Sequential);

    internal static AiWorkflowEdge FanOut(string from, string to) => new(from, to, AiEdgeKinds.FanOut);

    internal static AiWorkflowEdge FanIn(string from, string to, string? dataFrom = null)
        => new(from, to, AiEdgeKinds.FanIn, DataFrom: dataFrom);

    internal static AiWorkflowEdge Branch(string from, string to, string? condition = null)
        => new(from, to, AiEdgeKinds.Branch, condition);
}

/// <summary>一套内置模板的声明：固定主键 + 稳定模板键 + 编排 DSL + 版本快照配置。</summary>
public sealed record AiAgentTemplateSeed(
    long Id,
    string TemplateKey,
    string Name,
    string CanvasCategory,
    string Description,
    string OrchestrationMode,
    AiWorkflowDsl Workflow,
    AiAgentDraftConfig Config);
