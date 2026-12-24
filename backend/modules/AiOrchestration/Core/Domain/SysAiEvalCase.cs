using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Domain;

/// <summary>
/// 评测用例（sys_ai_eval_case）：一条生产轨迹转换而来的回归用例。
/// <para><see cref="InputJson"/> 承载 query + 初始全局变量；<see cref="ExpectationJson"/> 承载期望终态输出；
/// <see cref="Threshold"/> 为该用例的达标分数阈值（0~1，含）。</para>
/// </summary>
public class SysAiEvalCase : AuditableEntity, IAggregateRoot
{
    /// <summary>标题列最大长度</summary>
    public const int TitleMaxLength = 200;

    /// <summary>JSON 明细长度上限（超出截断；正常轨迹远小于该值）</summary>
    public const int JsonMaxLength = 8_000;

    /// <summary>默认达标阈值：分数 ≥ 0.6 视为通过</summary>
    public const double DefaultThreshold = 0.6;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>所属评测集（sys_ai_eval_set.id）</summary>
    public long SetId { get; set; }

    /// <summary>用例标题（默认取query摘要）</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>输入 JSON：{"query":"...","variables":{...}}（camelCase）</summary>
    public string InputJson { get; set; } = string.Empty;

    /// <summary>期望 JSON：{"expected":"..."}（camelCase；由终端节点输出提取）</summary>
    public string ExpectationJson { get; set; } = string.Empty;

    /// <summary>来源生产运行（sys_ai_workflow_run.id）；手工用例为空</summary>
    public long? SourceRunId { get; set; }

    /// <summary>达标分数阈值（0~1，含）</summary>
    public double Threshold { get; set; } = DefaultThreshold;
}
