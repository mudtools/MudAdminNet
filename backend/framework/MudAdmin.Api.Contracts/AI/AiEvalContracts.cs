using System.Text.Json;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 评测运行状态（sys_ai_eval_run）：批跑从 Pending 开跑，收敛为 Succeeded/Failed；终态不可逆。
/// </summary>
public static class AiEvalRunStatuses
{
    public const string Pending = "Pending";
    public const string Running = "Running";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";

    /// <summary>全部合法取值</summary>
    public static readonly IReadOnlyList<string> All = [Pending, Running, Succeeded, Failed];

    /// <summary>终态集合：进入即不可再迁移</summary>
    public static IReadOnlySet<string> TerminalStatuses { get; } =
        new HashSet<string>(StringComparer.Ordinal) { Succeeded, Failed };

    /// <summary>状态迁移是否合法：Pending→Running/Failed，Running→Succeeded/Failed，终态不可逆。</summary>
    public static bool IsValidTransition(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            return true;
        }

        if (TerminalStatuses.Contains(from))
        {
            return false;
        }

        return from switch
        {
            Pending => to is Running or Failed,
            Running => to is Succeeded or Failed,
            _ => false
        };
    }
}

/// <summary>评测执行模式（live 真实模型执行 / recorded 按来源轨迹录制载荷确定性回放）。</summary>
public static class AiEvalReplayModes
{
    public const string Live = "live";
    public const string Recorded = "recorded";

    public static readonly IReadOnlyList<string> All = [Live, Recorded];

    public static bool IsValid(string? mode)
        => string.Equals(mode, Live, StringComparison.Ordinal)
            || string.Equals(mode, Recorded, StringComparison.Ordinal);
}

/// <summary>
/// 评测策略：一批用例可在多个策略间横向对比。
/// <paramref name="ReplayMode"/> 取 <see cref="AiEvalReplayModes.Live"/> 或 <see cref="AiEvalReplayModes.Recorded"/>：
/// recorded 模式只读来源运行的事件回放载荷，绝不触达真实模型与工具（含写动作）。
/// <paramref name="CitationFocused"/> 为 true 时裁判额外给出引用准确率。
/// </summary>
public sealed record AiEvalStrategy(string Label, string ModelKey, string ReplayMode = AiEvalReplayModes.Live,
    bool CitationFocused = false);

/// <summary>
/// 评测用例输入：<paramref name="Query"/> 为本轮用户输入，<paramref name="Variables"/> 为初始全局变量（JSON），
/// <paramref name="SourceRunId"/> 为来源生产轨迹——非空且策略冻结工具时按该轨迹的节点输出重建工具结果注入表。
/// </summary>
public sealed record AiEvalCaseInput(string Query, JsonElement Variables, long? SourceRunId = null);

/// <summary>一次「用例 × 策略」的执行结果。</summary>
public sealed record AiEvalExecutionResult(
    string Status,
    string? Content,
    string? ErrorCode,
    int InputTokens,
    int OutputTokens);

/// <summary>
/// 评测执行端口：由 AI 层适配——按发布快照编译图、装配节点端口、
/// 以评测输入驱动调度器并以 <see cref="AiEvalStrategy.ModelKey"/> 覆写模型键；
/// 模块只依赖契约，不自行解析快照或接触适配器。
/// </summary>
public interface IAiEvalExecutionPort
{
    /// <summary>执行一个用例；返回状态与终态输出（无终态输出时 Content 为空）。</summary>
    Task<AiEvalExecutionResult> ExecuteAsync(long agentId, long agentVersionId,
        AiEvalCaseInput input, AiEvalStrategy strategy, CancellationToken ct = default);
}

/// <summary>由生产轨迹创建评测集的入参。</summary>
public sealed record AiEvalSetDraft(
    string Name,
    string? Description,
    long AgentId,
    long AgentVersionId,
    long? OwnerUserId,
    IReadOnlyList<long> SourceRunIds,
    double Threshold = 0.6);
