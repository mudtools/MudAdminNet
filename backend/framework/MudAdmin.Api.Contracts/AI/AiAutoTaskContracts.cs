namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// AI 自动任务（业务化任务定义）前端交互层契约（docs/需求说明-05-AI.md FR-17.16）：
/// 请求按业务字段入参，jobParams 的序列化与解析只在后端完成；
/// 所有雪花 ID（jobId/agentId/recipientUserIds/userId/ownerUserId/runId）对外均为字符串。
/// </summary>
public sealed record AiAutoTaskScheduleBo(
    string? Kind,
    string? Time,
    int? WeekDay,
    int? DayOfMonth,
    string? CustomCron);

/// <summary>创建/编辑 AI 自动任务请求体（执行器由后端固定为 aiAgentRun）</summary>
public sealed record AiAutoTaskBo(
    string? JobName,
    string? Description,
    string? AgentId,
    string? TaskPrompt,
    string? RunIdentity,
    int? MaxTurns,
    int? BudgetTokens,
    int? TimeoutSeconds,
    IReadOnlyList<string>? WriteToolWhitelist,
    IReadOnlyList<string>? RecipientUserIds,
    bool? RetryOnFailure,
    AiAutoTaskScheduleBo? Schedule,
    bool Paused);

/// <summary>执行计划结构（由 Cron 反解析或创建入参回显）</summary>
public sealed record AiAutoTaskScheduleDto(
    string Kind,
    string? Time,
    int? WeekDay,
    int? DayOfMonth,
    string? CustomCron);

/// <summary>任务最近一次运行摘要（列表「最近结果」列）</summary>
public sealed record AiAutoTaskLastRunDto(
    string Id,
    string Status,
    string? ResultSummary,
    string? ErrorCode,
    DateTime? FinishedAt,
    DateTime? CreateTime,
    string DeliveryStatus);

/// <summary>任务定义视图（列表行与编辑回填共用）</summary>
public sealed record AiAutoTaskDto(
    string JobId,
    string JobName,
    string? Description,
    string? AgentId,
    string? AgentName,
    bool AgentAvailable,
    string? TaskPrompt,
    string RunIdentity,
    int? MaxTurns,
    int? BudgetTokens,
    int? TimeoutSeconds,
    IReadOnlyList<string> WriteToolWhitelist,
    IReadOnlyList<string> RecipientUserIds,
    bool RetryOnFailure,
    string TriggerType,
    string? CronExpression,
    int? IntervalSeconds,
    AiAutoTaskScheduleDto Schedule,
    bool Paused,
    bool Scheduled,
    string? SyncState,
    string? TriggerState,
    DateTimeOffset? NextFireTime,
    bool Manageable,
    string OwnerUserId,
    AiAutoTaskLastRunDto? LastRun,
    DateTime? CreateTime,
    DateTime? UpdateTime);

/// <summary>已发布且管理端可见的智能体候选</summary>
public sealed record AiAutoTaskAgentOption(string Id, string Name, string? Description, string? Icon);

/// <summary>可写入自动任务写工具白名单的工具候选（已注册写类且排除记忆写入类）</summary>
public sealed record AiAutoTaskToolOption(string ToolKey, string Name, string DisplayName, string Description);

/// <summary>表单约束与默认值（后端单一来源，前端不再硬编码）</summary>
public sealed record AiAutoTaskLimitsDto(
    int TaskPromptMaxChars,
    int JobNameMaxChars,
    int DescriptionMaxChars,
    int MaxWriteToolWhitelist,
    int MaxRecipientUserIds,
    int MaxTurnsMin,
    int MaxTurnsMax,
    int TimeoutSecondsMin,
    int TimeoutSecondsMax,
    int MaxTurnsDefault,
    int TimeoutSecondsDefault);

/// <summary>当前用户（接收人默认项）</summary>
public sealed record AiAutoTaskCurrentUserDto(string Id, string Name);

/// <summary>创建/编辑表单与筛选元数据（GET /ai/auto-task/options）</summary>
public sealed record AiAutoTaskOptionsDto(
    bool AutomationEnabled,
    AiAutoTaskLimitsDto Limits,
    AiAutoTaskCurrentUserDto? CurrentUser,
    IReadOnlyList<AiAutoTaskAgentOption> Agents,
    IReadOnlyList<AiAutoTaskToolOption> WriteTools);

/// <summary>接收人检索项（仅启用用户，最小字段）</summary>
public sealed record AiAutoTaskRecipientOption(string UserId, string NickName, string UserName);

/// <summary>执行计划换算与未来触发预览结果（非法输入返回 Valid=false 与原因，不抛异常）</summary>
public sealed record AiAutoTaskSchedulePreviewDto(
    string TriggerType,
    string? CronExpression,
    bool Valid,
    string? Error,
    IReadOnlyList<DateTimeOffset> NextFireTimes);
