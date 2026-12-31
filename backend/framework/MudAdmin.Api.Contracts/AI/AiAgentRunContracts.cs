using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// AI 自动运行记录契约（docs/需求说明-05-AI.md）：
/// 管理端列表 / 详情展示与投递消息共用；状态取值见 <c>SysAiAgentRun</c> 状态常量。
/// </summary>
public static class AiAgentRunErrorCodes
{
    /// <summary>总开关关闭</summary>
    public const string Disabled = "automation_disabled";

    /// <summary>任务创建者已失效（不存在 / 停用 / 删除）</summary>
    public const string OwnerInvalid = "identity_unavailable";

    /// <summary>关联的自定义任务已被删除</summary>
    public const string TaskMissing = "task_missing";

    /// <summary>任务参数无法解析为运行策略</summary>
    public const string TaskParamsInvalid = "task_params_invalid";

    /// <summary>任务未配置智能体</summary>
    public const string AgentMissing = "agent_missing";

    /// <summary>智能体未发布或已停用</summary>
    public const string AgentUnavailable = "agent_unavailable";

    /// <summary>达到轮次上限仍未收敛</summary>
    public const string MaxTurnsExceeded = "budget_turns_exceeded";

    /// <summary>达到 token 预算上限</summary>
    public const string BudgetExceeded = "budget_tokens_exceeded";

    /// <summary>达到墙钟超时</summary>
    public const string Timeout = "run_timeout";

    /// <summary>模型请求人工补充信息，自动模式无人可问</summary>
    public const string NeedsInput = "needs_input";

    /// <summary>存在无法自动闭环的提案</summary>
    public const string ProposalBlocked = "proposal_not_allowed";

    /// <summary>任务级写工具白名单含未注册或非写类工具键，运行前拒绝执行</summary>
    public const string InvalidWriteToolWhitelist = "invalid_write_tool_whitelist";

    /// <summary>实例掉线，租约被回收</summary>
    public const string Interrupted = "lease_lost";

    /// <summary>上游模型调用失败</summary>
    public const string ModelFailed = "model_unavailable";
}

/// <summary>
/// 自动运行恒禁用的记忆写入类工具键（工具目录与保存侧校验共用，避免两处各自维护名单漂移）。
/// </summary>
public static class AiAgentRunReservedTools
{
    /// <summary>保存长期记忆</summary>
    public const string SaveMemory = "save_memory";

    /// <summary>更正长期记忆</summary>
    public const string UpdateMemory = "update_memory";

    /// <summary>删除长期记忆</summary>
    public const string DeleteMemory = "delete_memory";

    /// <summary>自动运行恒剔除的记忆写入工具函数名集合</summary>
    public static IReadOnlySet<string> MemoryWriteToolNames { get; } =
        new HashSet<string>(StringComparer.Ordinal) { SaveMemory, UpdateMemory, DeleteMemory };
}

/// <summary>
/// 运行记录列表项：列表页一行所需的最小集合（不含轨迹与完整摘要）。
/// </summary>
public sealed record AiAgentRunListItem(
    long Id,
    string RunKey,
    long JobId,
    string JobName,
    string Status,
    string RunIdentity,
    long OwnerUserId,
    int Attempts,
    int UsedTurns,
    int MaxTurns,
    int UsedTokens,
    int BudgetTokens,
    string? ErrorCode,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string DeliveryStatus,
    DateTime CreateTime);

/// <summary>
/// 任务级运行策略（sys_job.job_params）：触发端与运行端共用的同一份解析结果，避免两处各写一套漂移。
/// 未声明的可选字段为 null，运行时按 Ai:Automation 默认值兜底。
/// </summary>
public sealed record AiAgentRunTaskOptions(
    long AgentId,
    string TaskPrompt,
    string? RunIdentity = null,
    int? MaxTurns = null,
    int? BudgetTokens = null,
    int? TimeoutSeconds = null,
    IReadOnlyList<string>? WriteToolWhitelist = null,
    IReadOnlyList<long>? RecipientUserIds = null,
    bool? RetryOnFailure = null,
    /// <summary>续跑来源运行主键：非空时本次运行复用该运行的会话（多轮累积），不存在或不可见则拒绝投递</summary>
    long? ResumeRunId = null)
{
    /// <summary>自动运行执行器名（与 MudAdmin.AI.Automation.AiAgentRunExecutor.ExecutorName 同值）</summary>
    public const string ExecutorName = "aiAgentRun";

    /// <summary>任务提示词长度上限（Schema 不支持长度约束，由应用层校验兜底）</summary>
    public const int MaxTaskPromptChars = 2_000;

    /// <summary>写工具白名单条数上限</summary>
    public const int MaxWriteToolWhitelist = 10;

    /// <summary>接收人条数上限</summary>
    public const int MaxRecipientUserIds = 50;

    /// <summary>
    /// 解析 <c>sys_job.job_params</c>；空白或非法 JSON 返回 null。
    /// 触发端、运行端、重跑与租约回收共用同一解析口径，避免各处私有实现漂移。
    /// </summary>
    public static AiAgentRunTaskOptions? Parse(string? jobParams)
    {
        if (string.IsNullOrWhiteSpace(jobParams))
        {
            return null;
        }

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<AiAgentRunTaskOptions>(
                jobParams, MudAdmin.SharedKernel.Serialization.JsonDefaults.Storage);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>是否声明了非空写工具白名单（system 模式据此拒绝落库 / 投递；派生属性不进入 job_params）</summary>
    [JsonIgnore]
    public bool HasWriteToolWhitelist
        => WriteToolWhitelist?.Any(static tool => !string.IsNullOrWhiteSpace(tool)) == true;

    /// <summary>
    /// job_params 落库口径：camelCase 且省略 null 字段（Schema 的 additionalProperties=false 与类型校验不接受 null 属性值）。
    /// 解析统一走 <see cref="Parse"/>（Storage 口径读取，忽略未知/空值差异）。
    /// </summary>
    private static readonly System.Text.Json.JsonSerializerOptions JobParamsJsonOptions =
        MudAdmin.SharedKernel.Serialization.JsonDefaults.CreateStorage(
            static options => options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

    /// <summary>序列化为 sys_job.job_params（只由后端调用，前端不接触 jobParams 文本）</summary>
    public string ToJobParamsJson()
        => System.Text.Json.JsonSerializer.Serialize(this, JobParamsJsonOptions);
}

/// <summary>任务参数字段名（job_params JSON 键；camelCase 由 JsonDefaults.Storage 保证）。</summary>
public static class AiAgentRunParamKeys
{
    public const string AgentId = "agentId";
    public const string TaskPrompt = "taskPrompt";
    public const string RunIdentity = "runIdentity";
    public const string MaxTurns = "maxTurns";
    public const string BudgetTokens = "budgetTokens";
    public const string TimeoutSeconds = "timeoutSeconds";
    public const string WriteToolWhitelist = "writeToolWhitelist";
    public const string RecipientUserIds = "recipientUserIds";
    public const string RetryOnFailure = "retryOnFailure";
    public const string ResumeRunId = "resumeRunId";
}

/// <summary>
/// aiAgentRun 执行参数 Schema（写入 JobExecutorAttribute.ParamsSchema）：
/// 只使用 JobParameterSchemaValidator 支持的子集，长度/条数约束由应用层校验兜底。
/// </summary>
public static class AiAgentRunTaskSchema
{
    public const string Json =
        """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["agentId", "taskPrompt"],
          "properties": {
            "agentId": { "type": "integer", "minimum": 1 },
            "taskPrompt": { "type": "string", "pattern": "\\S" },
            "runIdentity": { "type": "string", "enum": ["creator", "system"] },
            "maxTurns": { "type": "integer", "minimum": 1, "maximum": 50 },
            "budgetTokens": { "type": "integer", "minimum": 0 },
            "timeoutSeconds": { "type": "integer", "minimum": 10, "maximum": 3600 },
            "writeToolWhitelist": { "type": "array", "items": { "type": "string" } },
            "recipientUserIds": { "type": "array", "items": { "type": "integer" } },
            "retryOnFailure": { "type": "boolean" },
            "resumeRunId": { "type": "integer", "minimum": 1 }
          }
        }
        """;
}

/// <summary>
/// 运行记录筛选条件（管理端列表）：全部可选，空条件即全量分页。
/// 时间区间为半开 [BeginUtc, EndExclusiveUtc)，与既有查询口径一致。
/// </summary>
public sealed record AiAgentRunListFilter(
    long? JobId = null,
    string? Status = null,
    long? OwnerUserId = null,
    DateTime? BeginUtc = null,
    DateTime? EndExclusiveUtc = null,
    int PageNum = 1,
    int PageSize = 20);

/// <summary>
/// 运行记录详情快照：在列表项基础上补齐预算、错误与结果摘要，供详情页头部渲染。
/// </summary>
public sealed record AiAgentRunDetails(
    long Id,
    string RunKey,
    long JobId,
    string JobName,
    string Status,
    string RunIdentity,
    long OwnerUserId,
    long ExecutedUserId,
    string SessionId,
    long? AgentId,
    long? AgentVersionId,
    int Attempts,
    int UsedTurns,
    int MaxTurns,
    int UsedTokens,
    int BudgetTokens,
    string? ErrorCode,
    string? ErrorMessage,
    string? ResultSummary,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string DeliveryStatus,
    DateTime CreateTime,
    IReadOnlyList<AiToolCallTrace>? ToolCalls = null);

/// <summary>
/// 提案轨迹项（运行详情「提案」区）：只读展示工具键、状态与有效期；
/// 完整参数正文仍在 <c>sys_ai_tool_action.payload_json</c>，不在此重复暴露。
/// </summary>
public sealed record AiAgentRunProposalItem(
    long Id,
    string ToolKey,
    string Status,
    DateTime ExpireTime,
    DateTime CreateTime);

/// <summary>
/// 运行轨迹：按 <c>agent_version_id</c> 可回溯的快照 + 会话轮次 + 提案 + 工具调用 + 用量。
/// 轮次/提案按执行身份（executed_user_id）读取，与详情可见性口径一致。
/// </summary>
public sealed record AiAgentRunTrailResult(
    long Id,
    string RunKey,
    long JobId,
    string JobName,
    string Status,
    long OwnerUserId,
    long ExecutedUserId,
    string SessionId,
    long? AgentId,
    long? AgentVersionId,
    int UsedTurns,
    int MaxTurns,
    int UsedTokens,
    int BudgetTokens,
    IReadOnlyList<AiToolCallTrace> ToolCalls,
    /// <summary>检索轮次：search_knowledge 调用次数；精读/列举/大纲不计轮次（无结构变更，由 ToolCalls 聚合）</summary>
    int RetrievalRounds,
    /// <summary>检索工具调用明细（每次工具名 + 耗时摘要），按调用顺序</summary>
    IReadOnlyList<AiToolCallTrace> RetrievalToolCalls,
    IReadOnlyList<AiSessionTurnItem> Turns,
    IReadOnlyList<AiAgentRunProposalItem> Proposals);
