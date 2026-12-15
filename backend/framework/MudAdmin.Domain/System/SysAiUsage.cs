namespace MudAdmin.Domain.System;

/// <summary>
/// AI 用量记录（sys_ai_usage；docs/需求说明-05-AI.md）：追加型日志，一次用户请求一行（非逐 token），用于成本归因、失败率与配额判定。
/// <para>
/// 口径：<see cref="ModelKey"/> 为实际服务的模型（降级后即被降级到的模型），与配额计费口径一致；<see cref="DegradedFrom"/> 记降级来源（主模型 key），未降级为 null；
/// <see cref="Success"/> 为 false 时 token 一律为 0（上游未产生计费调用）。本表不继承 <c>LogicalDeleteEntity</c>：日志无删除语义，也不允许 del_flag 全局过滤器滤掉统计行。
/// </para>
/// </summary>
public class SysAiUsage : AuditableEntity
{
    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>调用者（数据权限隔离与"每用户每日配额"判定依据）</summary>
    public long UserId { get; set; }

    /// <summary>调用发生时的用户部门快照（后台任务为 null；看板按部门聚合基于快照，不随部门调动漂移）</summary>
    public long? DeptId { get; set; }

    /// <summary>实际服务的模型标识</summary>
    public string ModelKey { get; set; } = string.Empty;

    /// <summary>实际服务的上游模型名（模型改配置后仍可追溯当时用的上游模型）</summary>
    public string? ModelName { get; set; }

    /// <summary>会话标识（不含用户维度；空表示未建会话即失败）</summary>
    public string? SessionId { get; set; }

    /// <summary>父轮用量行标识（子智能体调用时指向父行；顶层请求为 null）</summary>
    public long? ParentTurnId { get; set; }

    /// <summary>实际发起本次调用的子智能体标识（顶层请求为 null）</summary>
    public long? SubAgentId { get; set; }

    /// <summary>引用链深度（顶层为 0，每下钻一层 +1）</summary>
    public int Depth { get; set; }

    /// <summary>降级来源模型标识（未降级为 null）</summary>
    public string? DegradedFrom { get; set; }

    /// <summary>场景标识（对话/索引/检索/记忆）；历史行可为空，读侧按对话归并</summary>
    public string? Scene { get; set; }

    /// <summary>输入 token（上游未返回用量时为 0）</summary>
    public int InputTokens { get; set; }

    /// <summary>输出 token（上游未返回用量时为 0）</summary>
    public int OutputTokens { get; set; }

    /// <summary>耗时（毫秒，整轮对话含工具调用）</summary>
    public int DurationMs { get; set; }

    /// <summary>是否成功产出回复</summary>
    public bool Success { get; set; }

    /// <summary>是否流式请求</summary>
    public bool Stream { get; set; }
}
