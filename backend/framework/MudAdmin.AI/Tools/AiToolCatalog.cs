using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.AI.Scheduling;
using MudAdmin.AI.Workflow;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Tools;

/// <summary>
/// AI 工具目录：工具来源的唯一合并、可见性与授权裁决点。
/// 来源只负责"有哪些工具"，本目录统一完成按 ToolKey 去重、ask 模式写工具过滤、
/// 角色授权过滤与单轮工具数预算；<c>AiTurnToolsetBuilder</c>、运行时信息与授权页共用同一口径。
/// </summary>
public sealed partial class AiToolCatalog : IAiToolCatalog
{
    /// <summary>工具名：当前登录用户</summary>
    public const string CurrentUserToolName = "get_current_user";

    /// <summary>工具名：服务端时间</summary>
    public const string ServerTimeToolName = "get_server_time";

    /// <summary>工具名：部门树</summary>
    public const string DepartmentTreeToolName = "get_department_tree";

    /// <summary>工具名：搜索系统用户</summary>
    public const string SearchUsersToolName = "search_system_users";

    /// <summary>工具名：字典项</summary>
    public const string DictItemsToolName = "get_dict_items";

    /// <summary>工具名：保存记忆</summary>
    public const string SaveMemoryToolName = AiAgentRunReservedTools.SaveMemory;

    /// <summary>工具名：检索记忆</summary>
    public const string SearchMemoryToolName = "search_memory";

    /// <summary>工具名：更正记忆</summary>
    public const string UpdateMemoryToolName = AiAgentRunReservedTools.UpdateMemory;

    /// <summary>工具名：遗忘记忆</summary>
    public const string DeleteMemoryToolName = AiAgentRunReservedTools.DeleteMemory;

    /// <summary>工具名：远程文件解析</summary>
    public const string ParseRemoteFileToolName = "parse_remote_file";

    /// <summary>工具名：系统文档检索</summary>
    public const string SearchDocumentsToolName = "search_documents";

    /// <summary>工具名：按 ID 读取系统文档正文</summary>
    public const string ReadDocumentToolName = "read_document";

    /// <summary>工具名：文档分类</summary>
    public const string ListDocumentCategoriesToolName = "list_document_categories";

    /// <summary>工具名：文档生成提案（提议 + 确认两阶段）</summary>
    public const string ProposeDocumentToolName = "propose_document";

    /// <summary>工具名：可发起流程发现</summary>
    public const string DiscoverStartableProcessesToolName = AiWorkflowToolNames.DiscoverStartableProcesses;

    /// <summary>工具名：发起表单字段结构</summary>
    public const string GetProcessFormFieldsToolName = AiWorkflowToolNames.GetProcessFormFields;

    /// <summary>工具名：当前用户待办分页</summary>
    public const string QueryPendingTasksToolName = AiWorkflowToolNames.QueryPendingTasks;

    /// <summary>工具名：待办完整上下文</summary>
    public const string QueryTaskDetailToolName = AiWorkflowToolNames.QueryTaskDetail;

    /// <summary>工具名：按业务单号查流程进度</summary>
    public const string QueryProcessProgressToolName = AiWorkflowToolNames.QueryProcessProgress;

    /// <summary>工具名：发起流程提案（提议 + 确认两阶段）</summary>
    public const string StartProcessProposalToolName = AiWorkflowToolNames.StartProcessProposal;

    /// <summary>工具名：待办审批提案（提议 + 确认两阶段）</summary>
    public const string CompleteTaskProposalToolName = AiWorkflowToolNames.CompleteTaskProposal;

    /// <summary>工具名：调度概览（A1）</summary>
    public const string GetSchedulingOverviewToolName = AiSchedulingToolNames.GetSchedulingOverview;

    /// <summary>工具名：任务清单（A2）</summary>
    public const string QueryJobListToolName = AiSchedulingToolNames.QueryJobList;

    /// <summary>工具名：执行历史分页（A3）</summary>
    public const string QueryJobLogsToolName = AiSchedulingToolNames.QueryJobLogs;

    /// <summary>工具名：失败诊断（A4）</summary>
    public const string DiagnoseJobFailureToolName = AiSchedulingToolNames.DiagnoseJobFailure;

    /// <summary>工具名：单次执行详情（A5）</summary>
    public const string GetJobExecutionDetailToolName = AiSchedulingToolNames.GetJobExecutionDetail;

    /// <summary>工具名：执行端实例（A6）</summary>
    public const string ListJobInstancesToolName = AiSchedulingToolNames.ListJobInstances;

    /// <summary>工具名：misfire 记录（A7）</summary>
    public const string QueryMisfireRecordsToolName = AiSchedulingToolNames.QueryMisfireRecords;

    /// <summary>工具名：可调度执行器目录（B1）</summary>
    public const string ListJobExecutorsToolName = AiSchedulingToolNames.ListJobExecutors;

    /// <summary>工具名：自定义任务定义（B2）</summary>
    public const string GetCustomJobDefinitionToolName = AiSchedulingToolNames.GetCustomJobDefinition;

    /// <summary>工具名：触发计划解释（B3）</summary>
    public const string ExplainTriggerPlanToolName = AiSchedulingToolNames.ExplainTriggerPlan;

    /// <summary>工具名：调度配置快照（B4）</summary>
    public const string CheckSchedulerConfigToolName = AiSchedulingToolNames.CheckSchedulerConfig;

    /// <summary>工具名：手动触发提案（C1）</summary>
    public const string ProposeTriggerJobToolName = AiSchedulingToolNames.ProposeTriggerJob;

    /// <summary>工具名：暂停提案（C2）</summary>
    public const string ProposePauseJobToolName = AiSchedulingToolNames.ProposePauseJob;

    /// <summary>工具名：恢复提案（C2）</summary>
    public const string ProposeResumeJobToolName = AiSchedulingToolNames.ProposeResumeJob;

    /// <summary>工具名：新建自定义任务提案（C3）</summary>
    public const string ProposeAddCustomJobToolName = AiSchedulingToolNames.ProposeAddCustomJob;

    /// <summary>工具名：修改自定义任务提案（C4）</summary>
    public const string ProposeUpdateCustomJobToolName = AiSchedulingToolNames.ProposeUpdateCustomJob;

    /// <summary>工具名：知识库多步检索（Agentic 检索源）</summary>
    public const string SearchKnowledgeToolName = AiRetrievalToolNames.SearchKnowledge;

    /// <summary>工具名：按分段主键精读知识正文</summary>
    public const string ReadChunkToolName = AiRetrievalToolNames.ReadChunk;

    /// <summary>工具名：列出当前用户可见的知识文档</summary>
    public const string ListDocumentsToolName = AiRetrievalToolNames.ListDocuments;

    /// <summary>工具名：读取知识文档大纲</summary>
    public const string NavigateTreeToolName = AiRetrievalToolNames.NavigateTree;

    /// <summary>工具名：图谱邻接遍历（实体关系有界扩展）</summary>
    public const string GraphExploreToolName = AiRetrievalToolNames.GraphExplore;

    /// <summary>工具名：本体三元组按需检索</summary>
    public const string TraverseOntologyToolName = AiRetrievalToolNames.TraverseOntology;

    /// <summary>工具名：可见分段正则/关键词全文定位</summary>
    public const string GrepChunksToolName = AiRetrievalToolNames.GrepChunks;

    /// <summary>工具名：按元数据 schema 结构化过滤文档</summary>
    public const string SearchMetadataToolName = AiRetrievalToolNames.SearchMetadata;

    public const string WebSearchToolName = AiInformationToolNames.WebSearch;
    public const string WebFetchToolName = AiInformationToolNames.WebFetch;
    public const string QuerySqlToolName = AiInformationToolNames.QuerySql;
    public const string ExecuteCodeToolName = AiSandboxToolNames.ExecuteCode;

    /// <summary>子智能体工具名前缀</summary>
    public const string AgentToolPrefix = "agent_";

    private static readonly IReadOnlySet<string> EmptyGranted = new HashSet<string>(StringComparer.Ordinal);

    private readonly IEnumerable<IAiToolSource> _sources;

    /// <summary>
    /// 记忆写入类工具：自动运行恒剔——无人值守任务不应改写用户长期记忆（既无人工确认，也无归属语义）。
    /// </summary>
    private static readonly IReadOnlySet<string> MemoryWriteToolNames = AiAgentRunReservedTools.MemoryWriteToolNames;

    private readonly IAiToolGrantProvider _grantProvider;
    private readonly IOptionsMonitor<AiOptions> _aiOptions;
    private readonly ILogger<AiToolCatalog> _logger;

    public AiToolCatalog(
        IEnumerable<IAiToolSource> sources,
        IAiToolGrantProvider grantProvider,
        IOptionsMonitor<AiOptions> aiOptions,
        ILogger<AiToolCatalog> logger)
    {
        _sources = sources;
        _grantProvider = grantProvider;
        _aiOptions = aiOptions;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiToolDescriptor>> ListAsync(CancellationToken ct = default)
    {
        // 授权页必须能看到全部可授权工具：技能与子智能体按当前端全量列出，
        // 否则 agent_* / skill_* 永远无法被角色授权，运行期必然默认拒绝。
        var context = AiToolSourceContext.Listing();
        var entries = await CollectAsync(context, ct);
        return entries.Select(entry => entry.Descriptor).ToList();
    }

    /// <summary>构建本次模型尝试实际下发的工具函数（唯一运行时入口）。</summary>
    public async Task<IReadOnlyList<AIFunction>> BuildTurnFunctionsAsync(AiTurnToolsetRequest request,
        CancellationToken ct = default)
    {
        var entries = await BuildTurnEntriesAsync(request, ct);
        return entries.Select(entry => entry.Function).ToList();
    }

    /// <summary>
    /// 同 <see cref="BuildTurnFunctionsAsync"/>，但保留每个函数的 ToolKey：
    /// 引导归因按元数据声明的工具键匹配，函数名经清洗后会丢失原始键信息。
    /// </summary>
    public async Task<IReadOnlyList<AiToolFunctionEntry>> BuildTurnEntriesAsync(AiTurnToolsetRequest request,
        CancellationToken ct = default)
    {
        var entries = await ResolveEntriesAsync(request, applyBudget: true, ct);
        return entries
            .Select(entry => new AiToolFunctionEntry(entry.Function, entry.Descriptor.ToolKey))
            .ToList();
    }

    /// <summary>
    /// 解析授权后的完整候选集；<paramref name="applyBudget"/>=false 时保留超预算部分，
    /// 供动态工具检索在「模型能力 ∩ 快照声明 ∩ 用户授权 ∩ 预算」裁剪后的候选集中挂载。
    /// </summary>
    internal async Task<IReadOnlyList<AiToolEntry>> ResolveEntriesAsync(AiTurnToolsetRequest request,
        bool applyBudget, CancellationToken ct = default)
    {
        var entries = await ResolveCoreAsync(ToContext(request), ct);
        return applyBudget ? ApplyToolBudget(entries) : entries;
    }

    /// <summary>按同一请求列出可见工具描述符（运行时信息页等只需名称/元数据的场景复用授权与预算口径）。</summary>
    public async Task<IReadOnlyList<AiToolDescriptor>> ListVisibleAsync(AiTurnToolsetRequest request,
        CancellationToken ct = default)
    {
        var entries = await ResolveEntriesAsync(request, applyBudget: true, ct);
        return entries.Select(entry => entry.Descriptor).ToList();
    }

    private static AiToolSourceContext ToContext(AiTurnToolsetRequest request)
        => new(request.IsSuperAdmin, request.RoleIds, request.Skills, request.ExcludeWriteTools,
            request.SkillRefs, request.SubAgents, request.SubContext, request.SubAgentInvoker,
            request.TurnScope, request.IncludeAllSubAgents, request.IncludeAllSkills,
            request.AutoExecutableWriteTools, request.Knowledge, request.KnowledgeIds,
            request.RetrievalMode, request.AgenticDepth, request.AgentId, request.AgentVersionId);

    /// <summary>合并 + ask 写过滤 + 自动运行白名单 + 授权过滤；不再做工具数预算裁剪。</summary>
    private async Task<IReadOnlyList<AiToolEntry>> ResolveCoreAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var entries = await CollectAsync(context, ct);

        // ask 模式：写类工具在装配期直接剔除（提案/记忆写入等），优先于超管旁路与角色授权
        if (context.ExcludeWriteTools)
        {
            entries = entries.Where(entry => !entry.Descriptor.WritesData).ToList();
        }

        // 自动运行：在既有裁剪之后再按任务级白名单收敛写工具，并恒剔记忆写入；
        // 未授权写工具对模型不可见，从源头消除「提案无法自动闭环」的静默失败。
        // null 表示交互模式，行为完全不变。
        // 白名单是精确工具键（business:* / mcp:* 等），必须与 Descriptor.ToolKey 比较：
        // 用 Name 比较会与 agent_/skill_ 同名工具错位放行，未注册键则永不命中而静默失效。
        if (context.AutoExecutableWriteTools is not null)
        {
            entries = entries
                .Where(entry => !entry.Descriptor.WritesData
                             || (context.AutoExecutableWriteTools.Contains(entry.Descriptor.ToolKey)
                                 && !MemoryWriteToolNames.Contains(entry.Descriptor.Name)))
                .ToList();
        }

        // 授权过滤必须先于工具数预算：先按可见性裁掉无授权工具，再按优先级取前 N，
        // 否则被预算截断的工具里可能混入无授权项，导致有授权工具被挤出本轮
        if (!context.IsSuperAdmin)
        {
            var granted = context.RoleIds.Count == 0
                ? EmptyGranted
                : await _grantProvider.GetGrantedToolKeysAsync(context.RoleIds, ct);
            entries = entries
                .Where(entry => !entry.Descriptor.RequiresGrant || granted.Contains(entry.Descriptor.ToolKey))
                .ToList();
        }

        return entries;
    }

    /// <summary>按来源注册顺序合并：来源顺序即优先级，同名 ToolKey 只保留首份定义。</summary>
    private async Task<IReadOnlyList<AiToolEntry>> CollectAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<AiToolEntry>();
        foreach (var source in _sources)
        {
            var items = await source.GetFunctionsAsync(context, ct);
            foreach (var item in items)
            {
                if (seen.Add(item.Descriptor.ToolKey))
                {
                    entries.Add(new AiToolEntry(item.Descriptor, item.Function));
                }
            }
        }

        return entries;
    }

    /// <summary>按固定优先级裁剪到 <c>Ai:Tools:MaxToolsPerTurn</c>；超出仅记 Warning，不影响其余工具。</summary>
    private IReadOnlyList<AiToolEntry> ApplyToolBudget(IReadOnlyList<AiToolEntry> entries)
    {
        var limit = _aiOptions.CurrentValue.Tools.MaxToolsPerTurn;
        if (limit <= 0 || entries.Count <= limit)
        {
            return entries;
        }

        Log.LogToolBudgetExceeded(_logger, entries.Count, limit);
        return entries.Take(limit).ToList();
    }

    /// <summary>子智能体工具名（agent_{id}）。</summary>
    public static string AgentToolName(long agentId) => $"{AgentToolPrefix}{agentId}";

    /// <summary>授权裁剪后的工具条目：描述符 + 运行期函数（动态检索与挂载复用同一份候选）。</summary>
    internal sealed record AiToolEntry(AiToolDescriptor Descriptor, AIFunction Function);

    /// <summary>可见工具函数与其稳定工具键（护栏归因用）。</summary>
    public sealed record AiToolFunctionEntry(AIFunction Function, string ToolKey);

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "单轮工具数 {Count} 超过上限 {Limit}，已按来源注册顺序裁剪")]
        public static partial void LogToolBudgetExceeded(ILogger logger, int count, int limit);
    }
}
