using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.AI.Chat.Turns;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>
/// 知识检索工具来源（注册表）：<c>search_knowledge</c> / <c>read_chunk</c> / <c>list_documents</c> /
/// <c>grep_chunks</c> / <c>search_metadata</c>。
/// <para>
/// 只在真实对话构建且有效检索模式为 agentic、部署总闸开启、智能体绑定库非空时产出；未绑定轮次（授权页列举）
/// 只产出占位函数。模式门控、预算装配与快照裁剪在此收口，具体工具实现分散到各自类型。
/// </para>
/// </summary>
internal sealed class RetrievalToolSource(
    IEnumerable<IAiRetrievalTool> tools,
    IOptionsMonitor<AiOptions> options,
    ILogger<RetrievalToolSource> logger) : IAiToolSource
{
    /// <summary>产出顺序即裁剪优先级，与既有工具目录口径一致。</summary>
    private static readonly string[] ToolOrder =
    [
        AiToolCatalog.SearchKnowledgeToolName,
        AiToolCatalog.ReadChunkToolName,
        AiToolCatalog.ListDocumentsToolName,
        AiToolCatalog.GrepChunksToolName,
        AiToolCatalog.SearchMetadataToolName
    ];

    private readonly Dictionary<string, IAiRetrievalTool> _tools = tools.ToDictionary(
        tool => tool.ToolName,
        StringComparer.Ordinal);

    public string Key => "retrieval";

    public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context, CancellationToken ct)
    {
        var config = context.Knowledge;
        var mode = AiRetrievalModes.Normalize(context.RetrievalMode ?? config?.RetrievalMode);
        var knowledgeIds = context.KnowledgeIds;
        // 生效（经全局硬上限钳制）的轮次预算：占位与真实挂载共用同一口径，
        // 避免描述文案仍写中等档名义轮次而与实际可用轮次漂移。
        var eligible = IsAgenticEligible(mode, config, knowledgeIds);
        // eligible 已隐含 config 非空，复合条件仅为编译器流分析保留可空收窄
        var budget = eligible && config is not null
            ? AiAgenticBudget.Create(context.AgenticDepth ?? config.AgenticDepth, options.CurrentValue, logger)
            : null;

        if (context.TurnScope is null)
        {
            var listing = AiRetrievalToolDescriptions.Create(
                budget?.MaxRounds ?? Math.Max(1, options.CurrentValue.Rag.Agentic.DepthBudgets.Medium.MaxRounds));
            return Task.FromResult<IReadOnlyList<AiToolFunction>>(Selected(context.Skills)
                .Select(name => Build(name, listing, static (tool, description) => tool.CreatePlaceholder(description)))
                .ToList());
        }

        // eligible 为真时以下判空恒不成立，仅为编译器流分析保留可空收窄
        if (!eligible || budget is null || config is null || knowledgeIds is not { Count: > 0 })
        {
            return Task.FromResult<IReadOnlyList<AiToolFunction>>([]);
        }
        var payload = new AiRetrievalToolContext(context.TurnScope, context.AgentId, context.AgentVersionId,
            knowledgeIds, config, budget);
        var descriptions = AiRetrievalToolDescriptions.Create(budget.MaxRounds);
        return Task.FromResult<IReadOnlyList<AiToolFunction>>(Selected(context.Skills)
            .Select(name => Build(name, descriptions, (tool, description) => tool.CreateFunction(payload, description)))
            .ToList());
    }

    /// <summary>
    /// Agentic 挂载判定：有效检索模式为 agentic、部署总闸开启、智能体绑定库非空且允许召回。
    /// 占位路径与真实构建共用，保证两条路径的轮次预算口径一致。
    /// </summary>
    private bool IsAgenticEligible(string mode, AiAgentKnowledgeConfig? config, IReadOnlyList<long>? knowledgeIds)
        => string.Equals(mode, AiRetrievalModes.Agentic, StringComparison.Ordinal)
           && options.CurrentValue.Rag.AgenticRetrievalEnabled
           && config is not null
           && config.RecallEnabled
           && knowledgeIds is { Count: > 0 };

    private static IEnumerable<string> Selected(AiAgentSkillsConfig? skills)
        => ToolOrder.Where(name => AiToolSnapshotNames.IsSelected(skills, name));

    private AiToolFunction Build(string toolName, AiRetrievalToolDescriptions descriptions,
        Func<IAiRetrievalTool, string, AIFunction> factory)
    {
        var description = Describe(descriptions, toolName);
        return new AiToolFunction(AiToolDescriptors.Retrieval(toolName, description),
            factory(_tools[toolName], description));
    }

    private static string Describe(AiRetrievalToolDescriptions descriptions, string toolName) => toolName switch
    {
        AiToolCatalog.SearchKnowledgeToolName => descriptions.SearchKnowledge,
        AiToolCatalog.ReadChunkToolName => descriptions.ReadChunk,
        AiToolCatalog.ListDocumentsToolName => descriptions.ListDocuments,
        AiToolCatalog.GrepChunksToolName => descriptions.GrepChunks,
        _ => descriptions.SearchMetadata
    };
}
