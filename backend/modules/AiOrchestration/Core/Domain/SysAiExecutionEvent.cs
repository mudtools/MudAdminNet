namespace MudAdmin.Modules.AiOrchestration.Domain;

/// <summary>
/// append-only 执行事件（sys_ai_execution_event）：仅收录编排域细粒度控制事件。
/// <para>
/// 收录判据：节点起止、分支命中、变量读写、工具调用与结果摘要、模型调用元信息（不含原始响应正文）、
/// 检查点、挂起/恢复、提案、错误；token 明细与模型原文仍归 <c>sys_ai_usage</c> 与对话轮次，避免双写双计。
/// </para>
/// <para>追加写入、不改写不删除；<see cref="Seq"/> 为运行内单调逻辑时钟，由存储分配。</para>
/// </summary>
public sealed class SysAiExecutionEvent : EntityBase
{
    /// <summary>事件类型列最大长度</summary>
    public const int EventTypeMaxLength = 32;

    /// <summary>节点 id 列最大长度</summary>
    public const int NodeIdMaxLength = 128;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>所属编排运行（sys_ai_workflow_run.id）</summary>
    public long RunId { get; set; }

    /// <summary>运行内单调递增逻辑时钟（从 1 开始）</summary>
    public long Seq { get; set; }

    /// <summary>因果父事件 ID（无父为空）</summary>
    public long? ParentEventId { get; set; }

    /// <summary>事件类型（见 AiExecutionEventTypes）</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>关联节点 id（运行级事件为空）</summary>
    public string? NodeId { get; set; }

    /// <summary>结构化载荷 JSON</summary>
    public string PayloadJson { get; set; } = string.Empty;

    /// <summary>写入时间（由审计 AOP 填充，UTC）</summary>
    public DateTime? CreateTime { get; set; }
}
