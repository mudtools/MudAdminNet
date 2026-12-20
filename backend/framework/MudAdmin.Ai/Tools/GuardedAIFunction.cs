using System.Diagnostics;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;

using Microsoft.Extensions.AI;

using MudAdmin.Ai.Tools;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Ai;

/// <summary>
/// 工具运行时护栏装饰器（docs/需求说明-05-AI.md）：工具级超时、异常转结构化错误信封、结果硬上限、
/// 耗时与字符数指标。超时用链接令牌，不吞用户主动取消；错误统一为 JSON 文本供模型换工具或收口。
/// 元数据（<see cref="UnderlyingMethod"/>/<see cref="AdditionalProperties"/>/<see cref="JsonSerializerOptions"/>）
/// 必须完整转发，否则依赖反射元数据的中间件退化。截断只对字符串结果生效，文档工具先按业务上限
/// 内部截断并返回合法 JSON，避免把 JSON 截成非法文本。
/// </summary>
internal sealed class GuardedAIFunction(
    AIFunction inner,
    TimeSpan timeout,
    int maxResultChars,
    AiToolTurnBudget budget,
    AiAutoRunBudget? autoRun = null,
    string? toolKey = null,
    AiSkillGuidanceTracker? skillGuidance = null) : AIFunction
{
    /// <summary>护栏结果口径：成功执行（预算耗尽/超时/失败各自单列，不参与引导归因）。</summary>
    private const string SuccessOutcome = "success";

    private static readonly JsonSerializerOptions ErrorSerializerOptions =
        JsonDefaults.CreateWeb(options => options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

    public override string Name => inner.Name;

    public override string Description => inner.Description;

    public override MethodInfo? UnderlyingMethod => inner.UnderlyingMethod;

    public override JsonSerializerOptions JsonSerializerOptions => inner.JsonSerializerOptions;

    public override JsonElement JsonSchema => inner.JsonSchema;

    public override JsonElement? ReturnJsonSchema => inner.ReturnJsonSchema;

    public override IReadOnlyDictionary<string, object?> AdditionalProperties => inner.AdditionalProperties;

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        // 自动运行轮次上限优先于单轮工具预算：越限即要求模型收口，避免「预算层层嵌套」导致失控
        if (autoRun is not null && !autoRun.TryBeginCall(out var autoRunError))
        {
            return await CompleteAsync(Error("agent_run_limit_exceeded", autoRunError!),
                "budget_exhausted", 0, cancellationToken).ConfigureAwait(false);
        }

        if (!budget.TryBeginCall(out var budgetError))
        {
            return await CompleteAsync(Error("tool_budget_exhausted", budgetError!),
                "budget_exhausted", 0, cancellationToken).ConfigureAwait(false);
        }

        var startedAt = Stopwatch.GetTimestamp();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            var result = await inner.InvokeAsync(arguments, timeoutCts.Token).ConfigureAwait(false);
            // 单条上限同时受“本轮剩余字符预算”约束，避免单条结果就把整轮预算吃光
            var limit = Math.Max(1, Math.Min(maxResultChars, budget.RemainingChars));
            var clamped = Clamp(result, limit);
            return await CompleteAsync(clamped, SuccessOutcome,
                Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return await CompleteAsync(
                Error("tool_timeout", $"工具执行超时（{timeout.TotalSeconds:0} 秒）"),
                "timeout", Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // 只透出可读原因，不把堆栈交给模型；
            // 子智能体链路的业务错误码（agent_depth_exceeded / subagent_unavailable 等）必须原样透传，
            // 否则模型与前端只能看到笼统的 tool_failed，无法据此降级或提示。
            var (code, message) = ex is AiChatException chatException
                ? (chatException.ErrorCode, chatException.Message)
                : ("tool_failed", $"工具执行失败：{ex.Message}");
            return await CompleteAsync(Error(code, message), "failed",
                Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>登记预算与指标；每分支只调用一次，避免重复计数。成功时顺带做技能引导归因。</summary>
    private async ValueTask<object?> CompleteAsync(object? result, string outcome, double elapsedMs,
        CancellationToken cancellationToken)
    {
        var chars = AsString(result)?.Length ?? 0;
        budget.CompleteCall(chars);
        var tags = new KeyValuePair<string, object?>[] { new("tool", Name), new("result", outcome) };
        AiToolMetrics.CallCount.Add(1, tags[0], tags[1]);
        AiToolMetrics.Duration.Record(elapsedMs, tags[0]);
        if (chars > 0)
        {
            AiToolMetrics.ResultChars.Record(chars, tags[0]);
        }

        // 引导归因只记「实际执行成功」的调用：超时/失败说明技能提示未能落地，不应计为引导效果
        if (outcome == SuccessOutcome && toolKey is not null && skillGuidance is not null)
        {
            await skillGuidance.MarkSuccessAsync(toolKey, cancellationToken).ConfigureAwait(false);
        }
        return result;
    }

    private static object? Clamp(object? result, int limit)
    {
        var text = AsString(result);
        if (text is null || limit <= 0 || text.Length <= limit)
        {
            return result;
        }

        // P2-2：若结果含技能注入边界，截断时必须保留完整的结束边界，避免防注入隔离块被截断破坏
        string content;
        if (AiSkillToolBuilder.TryReadBoundaries(text, out var endMarker))
        {
            var suffixLength = endMarker.Length + 1; // "…" + 结束边界
            var headLength = Math.Clamp(limit - suffixLength, 0, text.Length);
            content = string.Concat(text.AsSpan(0, headLength), "…", endMarker);
        }
        else
        {
            content = text[..limit];
        }

        return JsonSerializer.Serialize(new
        {
            error = "tool_result_truncated",
            message = $"工具返回内容超过单条上限（{limit} 字符），已截断；请缩小范围后重试",
            truncated = true,
            chars = text.Length,
            content
        }, ErrorSerializerOptions);
    }

    /// <summary>兼容框架把字符串结果规范化成 <see cref="JsonElement"/> 的情况。</summary>
    private static string? AsString(object? result)
        => result switch
        {
            string text => text,
            JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString(),
            _ => null
        };

    private static string Error(string code, string message)
        => JsonSerializer.Serialize(new { error = code, message }, ErrorSerializerOptions);
}
