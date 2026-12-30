using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Eval;

/// <summary>
/// 轨迹装配输入：来源运行标识 + 重建出的用户问题/初始变量，可选用例标签。
/// </summary>
internal sealed record AiEvalTraceSource(
    long RunId,
    string Query = "",
    IReadOnlyDictionary<string, JsonElement>? Variables = null,
    string? Label = null);

/// <summary>
/// trace 装配纯函数支持：终答提取、输入序列化、标题截断与画布变量投影。
/// 不注入任何外部端口，<see cref="AiEvalSetBuilder"/> 与自动回归服务共用同一份口径。
/// </summary>
internal static class AiEvalTraceSupport
{
    /// <summary>
    /// 由轨迹与事件时间线装配一条评测用例：<paramref name="expectation"/> 为空时以该 run 实际终答为期望基线，
    /// 否则按人工给定期望固化；<see cref="SysAiEvalCase.SetId"/> 由调用方落库前补齐。
    /// </summary>
    public static SysAiEvalCase BuildCase(AiEvalTraceSource run, IReadOnlyList<AiExecutionEventRow> events,
        string? expectation = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(events);

        var expected = expectation ?? AiReplayOutput.ExtractTerminalContent(events);
        return new SysAiEvalCase
        {
            Title = BuildTitle(run),
            InputJson = SerializeInput(run.Query, run.Variables, run.RunId),
            ExpectationJson = JsonSerializer.Serialize(new { expected }, JsonDefaults.Storage),
            SourceRunId = run.RunId,
        };
    }

    /// <summary>标题：优先用例标签，其次 query 摘要，最后「轨迹 {runId}」兜底。</summary>
    public static string BuildTitle(AiEvalTraceSource run)
    {
        if (!string.IsNullOrWhiteSpace(run.Label))
        {
            return Truncate(run.Label, SysAiEvalCase.TitleMaxLength);
        }

        if (!string.IsNullOrWhiteSpace(run.Query))
        {
            return Truncate(run.Query.ReplaceLineEndings(" ").Replace('\n', ' ').Replace('\r', ' '),
                SysAiEvalCase.TitleMaxLength);
        }

        return $"轨迹 {run.RunId}";
    }

    /// <summary>输入 JSON：query + 去 "variables:" 前缀的初始全局变量 + 来源轨迹标识。</summary>
    public static string SerializeInput(string query, IReadOnlyDictionary<string, JsonElement>? variables,
        long runId)
    {
        var payload = new
        {
            query = query ?? string.Empty,
            variables = variables ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            // 来源轨迹：执行适配器据此重建工具冻结表（离线只读）
            sourceRunId = (long?)runId,
        };
        return JsonSerializer.Serialize(payload, JsonDefaults.Storage);
    }

    /// <summary>画布变量投影：仅取 "variables:" 前缀键，保留执行期语义。</summary>
    public static IReadOnlyDictionary<string, JsonElement>? ToVariables(AiCanvasState? canvas)
    {
        if (canvas is null)
        {
            return null;
        }

        var variables = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var pair in canvas.Variables)
        {
            if (pair.Key.StartsWith("variables:", StringComparison.Ordinal))
            {
                variables[pair.Key["variables:".Length..]] = pair.Value;
            }
        }

        return variables;
    }

    /// <summary>检查点状态恢复：脏载荷返回 null，不影响其余轨迹提取。</summary>
    public static AiCanvasState? TryRestore(string stateJson)
    {
        try
        {
            return AiCanvasState.Restore(stateJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Truncate(string value, int maxLength) => value.Length <= maxLength
        ? value
        // 省略号计入列长：截到 maxLength-1 再补「…」，避免写出超过 varchar(200) 的标题
        : value[..(maxLength - 1)] + "…";
}
