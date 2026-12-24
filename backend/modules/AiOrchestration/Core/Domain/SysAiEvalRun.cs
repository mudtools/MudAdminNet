using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Domain;

/// <summary>
/// 评测运行（sys_ai_eval_run）：一批用例 × 多个策略的批跑记录与回归报告（FR-F.4）。
/// <para>状态迁移一律条件更新（CAS），终态不可逆；报告 JSON 承载按策略聚合的分数、达标数与逐用例理由。</para>
/// </summary>
public class SysAiEvalRun : AuditableEntity, IAggregateRoot
{
    /// <summary>策略标签列最大长度</summary>
    public const int StrategyLabelMaxLength = 128;

    /// <summary>模型键列最大长度</summary>
    public const int ModelKeyMaxLength = 64;

    /// <summary>错误码列最大长度</summary>
    public const int ErrorCodeMaxLength = 64;

    /// <summary>错误信息最大长度（超出截断）</summary>
    public const int ErrorMessageMaxLength = 500;

    /// <summary>主键（应用侧雪花）</summary>
    public long Id { get; set; }

    /// <summary>评测集（sys_ai_eval_set.id）</summary>
    public long EvalSetId { get; set; }

    /// <summary>策略组合标签（如「基线 model-a / 对照 model-b」）</summary>
    public string StrategyLabel { get; set; } = string.Empty;

    /// <summary>策略明细 JSON：[{label,modelKey,freezeTools}]（camelCase）</summary>
    public string StrategyJson { get; set; } = string.Empty;

    /// <summary>状态（见 AiEvalRunStatuses；终态不可逆）</summary>
    public string Status { get; set; } = AiEvalRunStatuses.Pending;

    /// <summary>执行总数（用例数 × 策略数）</summary>
    public int TotalCases { get; set; }

    /// <summary>达标数（分数 ≥ 用例阈值）</summary>
    public int PassedCases { get; set; }

    /// <summary>平均分（全部执行的算术平均，未达标/失败计 0）</summary>
    public double AvgScore { get; set; }

    /// <summary>回归报告 JSON（按策略聚合 + 逐用例理由）</summary>
    public string? ReportJson { get; set; }

    /// <summary>开始时刻（UTC）</summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>结束时刻（UTC）</summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>终态错误码</summary>
    public string? ErrorCode { get; set; }

    /// <summary>终态错误信息</summary>
    public string? ErrorMessage { get; set; }
}
