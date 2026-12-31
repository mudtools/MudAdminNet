using Mediator;

using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.Application.AI.Automation;

/// <summary>AI 自动任务定义列表（非超管仅返回本人创建的任务；含计划结构、运行态与最近结果）</summary>
public sealed record GetAiAutoTaskListQuery : IQuery<IReadOnlyList<AiAutoTaskDto>>;

/// <summary>AI 自动任务表单与筛选元数据（总开关、默认值/上限、当前用户、已发布智能体、可写工具候选）</summary>
public sealed record GetAiAutoTaskOptionsQuery : IQuery<AiAutoTaskOptionsDto>;

/// <summary>接收人检索（仅启用用户，最小字段，最多 20 条）</summary>
public sealed record SearchAiAutoTaskRecipientsQuery(string? Keyword)
    : IQuery<IReadOnlyList<AiAutoTaskRecipientOption>>;

/// <summary>执行计划换算与未来 3 次触发时间预览（非法输入返回 Valid=false 与原因，不抛异常）</summary>
public sealed record PreviewAiAutoTaskScheduleQuery(AiAutoTaskScheduleBo? Schedule)
    : IQuery<AiAutoTaskSchedulePreviewDto>;
