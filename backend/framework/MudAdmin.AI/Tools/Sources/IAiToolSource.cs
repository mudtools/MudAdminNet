using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>
/// 工具来源：只负责产出某一类工具条目（描述符 + 运行期函数），不参与授权与预算裁决；
/// 合并去重、ask 写工具过滤、角色授权过滤与单轮工具数预算统一由 <see cref="AiToolCatalog"/> 承担。
/// </summary>
public interface IAiToolSource
{
    /// <summary>来源标识，用于日志与目录顺序定位</summary>
    string Key { get; }

    Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context, CancellationToken ct);
}

/// <summary>来源产出的工具条目：描述符承载授权键与展示信息，函数承载运行期调用。</summary>
public sealed record AiToolFunction(AiToolDescriptor Descriptor, AIFunction Function);

/// <summary>
/// 来源构建上下文：名单/技能/子智能体等按已发布快照裁剪，轮级作用域仅在真实对话构建时提供；
/// 列举/授权页场景 <see cref="TurnScope"/> 为 null，写类工具返回占位函数（只承载描述符，不产生副作用）。
/// </summary>
public sealed record AiToolSourceContext(
    bool IsSuperAdmin,
    IReadOnlyCollection<long> RoleIds,
    AiAgentSkillsConfig? Skills,
    bool ExcludeWriteTools,
    IReadOnlyList<long>? SkillRefs,
    IReadOnlyList<AiPublishedAgent> SubAgents,
    AiSubAgentCallContext? SubContext,
    IAiSubAgentInvoker? SubAgentInvoker,
    AiTurnToolScope? TurnScope,
    bool IncludeAllSubAgents = false,
    bool IncludeAllSkills = false,
    IReadOnlySet<string>? AutoExecutableWriteTools = null,
    /// <summary>知识配置快照（含检索模式/深度）；授权页为 null。</summary>
    AiAgentKnowledgeConfig? Knowledge = null,
    /// <summary>本轮已解析的知识库白名单；授权页为 null。</summary>
    IReadOnlyList<long>? KnowledgeIds = null,
    /// <summary>有效检索模式 prefetch/agentic（已受部署总闸约束）。</summary>
    string? RetrievalMode = null,
    /// <summary>有效检索深度 low/medium/high。</summary>
    string? AgenticDepth = null,
    /// <summary>智能体主键（检索请求与作用域断言需要）；授权页为 0。</summary>
    long AgentId = 0,
    /// <summary>智能体发布版本主键；授权页为 0。</summary>
    long AgentVersionId = 0)
{
    /// <summary>授权页列举口径：超管视角、无轮级作用域、不做 ask 写过滤，子智能体与技能按当前端全量列出。</summary>
    public static AiToolSourceContext Listing()
        => new(true, [], null, false, null, [], null, null, null, true, true,
            RetrievalMode: AiRetrievalModes.Prefetch,
            AgenticDepth: AiAgenticDepths.Medium);
}

/// <summary>
/// 发布快照 ToolNames 白名单口径：快照为 null 表示未声明裁剪（全部放行）；
/// 快照非空时只放行名单内的工具名，空名单即本轮不挂载该类工具。
/// 各业务来源共用本判定，避免模块工具绕过快照声明。
/// </summary>
internal static class AiToolSnapshotNames
{
    public static bool IsSelected(AiAgentSkillsConfig? skills, string toolName)
        => skills is null || (skills.ToolNames is not null && skills.ToolNames.Contains(toolName));
}

/// <summary>已知写类工具名（跨来源统一口径）：ask 模式据此硬过滤，与目录内部登记方式无关。</summary>
internal static class AiToolWriteNames
{
    public static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        AiToolCatalog.ProposeDocumentToolName,
        AiToolCatalog.SaveMemoryToolName,
        AiToolCatalog.UpdateMemoryToolName,
        AiToolCatalog.DeleteMemoryToolName,
        MudAdmin.Api.Contracts.Ai.AiWorkflowToolNames.StartProcessProposal,
        MudAdmin.Api.Contracts.Ai.AiWorkflowToolNames.CompleteTaskProposal,
        MudAdmin.Api.Contracts.Ai.AiSchedulingToolNames.ProposeTriggerJob,
        MudAdmin.Api.Contracts.Ai.AiSchedulingToolNames.ProposePauseJob,
        MudAdmin.Api.Contracts.Ai.AiSchedulingToolNames.ProposeResumeJob,
        MudAdmin.Api.Contracts.Ai.AiSchedulingToolNames.ProposeAddCustomJob,
        MudAdmin.Api.Contracts.Ai.AiSchedulingToolNames.ProposeUpdateCustomJob
    };
}

/// <summary>工具集运行时构建请求：一次携带当前用户、智能体技能快照与本次尝试的轮级作用域。</summary>
public sealed record AiTurnToolsetRequest(
    bool IsSuperAdmin,
    IReadOnlyCollection<long> RoleIds,
    AiAgentSkillsConfig? Skills,
    bool ExcludeWriteTools,
    IReadOnlyList<long>? SkillRefs,
    IReadOnlyList<AiPublishedAgent> SubAgents,
    AiSubAgentCallContext? SubContext,
    IAiSubAgentInvoker? SubAgentInvoker,
    AiTurnToolScope? TurnScope,
    bool IncludeAllSubAgents = false,
    bool IncludeAllSkills = false,
    IReadOnlySet<string>? AutoExecutableWriteTools = null,
    /// <summary>知识配置快照（含检索模式/深度）。</summary>
    AiAgentKnowledgeConfig? Knowledge = null,
    /// <summary>本轮已解析的知识库白名单。</summary>
    IReadOnlyList<long>? KnowledgeIds = null,
    /// <summary>有效检索模式 prefetch/agentic。</summary>
    string? RetrievalMode = null,
    /// <summary>有效检索深度 low/medium/high。</summary>
    string? AgenticDepth = null,
    /// <summary>智能体主键。</summary>
    long AgentId = 0,
    /// <summary>智能体发布版本主键。</summary>
    long AgentVersionId = 0);
