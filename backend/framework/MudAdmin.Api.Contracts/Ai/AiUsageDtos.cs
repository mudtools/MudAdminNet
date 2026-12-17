using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 单个用量聚合行（运营看板一行）：<see cref="Dimension"/> 为模型时是「模型 + 场景」，
/// 为用户 / 部门维度时是该用户 / 部门在窗口内的全部调用；对话、索引、检索、记忆仍分开统计，
/// 避免后台任务成本混进对话指标；Scene 为空的历史行按对话归并。
/// </summary>
public sealed class AiUsageItem
{
    /// <summary>聚合维度（model / user / dept），前端据此切换列展示</summary>
    public string Dimension { get; set; } = "model";

    /// <summary>模型标识（仅模型维度有值）</summary>
    public string? ModelKey { get; set; }

    /// <summary>模型显示名（仅模型维度有值）</summary>
    public string? ModelName { get; set; }

    /// <summary>发起用户主键（仅用户维度有值）</summary>
    public long? UserId { get; set; }

    /// <summary>发起用户昵称（响应前按 UserId 翻译）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]
    public string? UserName { get; set; }

    /// <summary>发起部门主键（仅部门维度有值，来自用量行快照）</summary>
    public long? DeptId { get; set; }

    /// <summary>发起部门名称（响应前按 DeptId 翻译）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptName { get; set; }

    /// <summary>场景（对话 / 索引 / 检索 / 记忆）</summary>
    public string Scene { get; set; } = AiUsageScenes.Chat;

    public int Calls { get; set; }

    public int Failures { get; set; }

    public int InputTokens { get; set; }

    public int OutputTokens { get; set; }

    public int AvgDurationMs { get; set; }
}

/// <summary>用量总览（GET /ai/usage/overview）：Days 为统计窗口（含今天），成功率按调用次数计，降级次数单列。</summary>
public sealed record AiUsageOverview(
    int Days,
    int TotalCalls,
    int Failures,
    double SuccessRate,
    int DegradedCalls,
    int InputTokens,
    int OutputTokens,
    int AvgDurationMs,
    IReadOnlyList<AiUsageItem> Items);

/// <summary>
/// 单条用量明细（GET /ai/usage/records）：按总览「模型 + 场景」汇总行下钻。
/// 口径与总览一致——<see cref="IsSubCall"/> 为 true 的子智能体调用贡献 Token 但不计入调用次数；
/// Scene 为空的历史行与总览一样按对话归并；<see cref="UserName"/> 由翻译链路在响应前回填。
/// </summary>
public sealed class AiUsageRecord
{
    /// <summary>用量记录主键</summary>
    public long Id { get; set; }

    /// <summary>调用发生时间（UTC）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>发起用户主键</summary>
    public long UserId { get; set; }

    /// <summary>发起用户昵称（响应前按 UserId 翻译，查不到时为空）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]
    public string? UserName { get; set; }

    /// <summary>发起部门主键（用量行快照；后台任务 / 历史行为空）</summary>
    public long? DeptId { get; set; }

    /// <summary>发起部门名称（响应前按 DeptId 翻译，查不到时为空）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptName { get; set; }

    /// <summary>模型标识</summary>
    public string ModelKey { get; set; } = string.Empty;

    /// <summary>模型名称快照</summary>
    public string? ModelName { get; set; }

    /// <summary>场景（chat / index / retrieval / memory；空值归入 chat）</summary>
    public string Scene { get; set; } = AiUsageScenes.Chat;

    /// <summary>是否成功</summary>
    public bool Success { get; set; }

    /// <summary>是否流式调用</summary>
    public bool Stream { get; set; }

    /// <summary>降级来源（未降级为空）</summary>
    public string? DegradedFrom { get; set; }

    /// <summary>输入 Token</summary>
    public int InputTokens { get; set; }

    /// <summary>输出 Token</summary>
    public int OutputTokens { get; set; }

    /// <summary>耗时（毫秒）</summary>
    public int DurationMs { get; set; }

    /// <summary>是否子智能体调用（贡献 Token，不计调用次数）</summary>
    public bool IsSubCall { get; set; }
}
