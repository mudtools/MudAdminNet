using Microsoft.Extensions.AI;

using MudAdmin.AI.Usage;

namespace MudAdmin.AI.Retrieval;

/// <summary>结构化模型调用的结果：正文与累计用量（含重试轮次）。</summary>
internal sealed record AiStructuredInvocation(
    string? Text,
    int InputTokens,
    int OutputTokens,
    int Attempts,
    bool ReasoningDisabled);

/// <summary>
/// 结构化 JSON 调用的统一重试口径：首轮按调用方预算直出，输出不可用时才重试一次。
/// 推理型模型会把输出预算全部耗在思考上（正文为空、用量中 reasoning_tokens 等于输出预算），
/// 此时关闭推理并抬升预算重试；非推理型的截断只抬升预算，避免向上游发送其不支持的参数。
/// </summary>
internal static class AiStructuredInvoker
{
    /// <summary>重试预算相对首轮的倍数。</summary>
    private const int RetryBudgetMultiplier = 4;

    /// <summary>默认重试预算上限：容纳常规结构化 JSON，同时约束推理开销。</summary>
    private const int DefaultMaxRetryOutputTokens = 8_000;

    /// <summary>单轮调用：温度固定 0，可选独立超时；返回正文与用量。</summary>
    private static async Task<CallResult> CallAsync(IChatClient client, ChatMessage prompt,
        int maxOutputTokens, ReasoningOptions? reasoning, TimeSpan? perCallTimeout, CancellationToken ct)
    {
        var timeout = perCallTimeout is null ? null : CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            if (perCallTimeout is { } timeoutValue)
            {
                timeout?.CancelAfter(timeoutValue);
            }

            var options = new ChatOptions { Temperature = 0f, MaxOutputTokens = maxOutputTokens, Reasoning = reasoning };
            var response = await client.GetResponseAsync([prompt], options, timeout?.Token ?? ct).ConfigureAwait(false);
            var (input, output) = AiResponseUsage.Read(response);
            return new CallResult(response.Text, input, output, response.Usage?.ReasoningTokenCount ?? 0);
        }
        finally
        {
            timeout?.Dispose();
        }
    }

    /// <summary>
    /// 执行结构化调用：<c>isUsable</c> 判定正文是否满足调用方的契约（解析成功/字段齐备），
    /// 不满足才重试；返回累计用量与重试信息。异常原样抛出，由调用方按既有降级语义处理。
    /// </summary>
    public static async Task<AiStructuredInvocation> InvokeAsync(
        IChatClient client,
        ChatMessage prompt,
        int maxOutputTokens,
        Func<string?, bool> isUsable,
        int? retryMaxOutputTokens = null,
        TimeSpan? perCallTimeout = null,
        CancellationToken ct = default)
    {
        var firstBudget = Math.Clamp(maxOutputTokens, 1, DefaultMaxRetryOutputTokens);
        var first = await CallAsync(client, prompt, firstBudget, reasoning: null, perCallTimeout, ct)
            .ConfigureAwait(false);
        if (isUsable(first.Text))
        {
            return new AiStructuredInvocation(first.Text, first.InputTokens, first.OutputTokens, 1, false);
        }

        // 实体关系一类的大 JSON 需要显式放宽重试预算，否则仍会因截断解析失败而降级。
        var retryBudget = retryMaxOutputTokens is { } explicitLimit
            ? Math.Clamp(explicitLimit, 1, int.MaxValue)
            : Math.Clamp(firstBudget * RetryBudgetMultiplier, 1, DefaultMaxRetryOutputTokens);
        // 仅在首轮确实消耗了思考 token 时才发送推理开关，避免非推理上游收到不识别的参数。
        var reasoning = first.ReasoningTokens > 0
            ? new ReasoningOptions { Effort = ReasoningEffort.None }
            : null;
        var retry = await CallAsync(client, prompt, retryBudget, reasoning, perCallTimeout, ct)
            .ConfigureAwait(false);
        return new AiStructuredInvocation(retry.Text,
            first.InputTokens + retry.InputTokens,
            first.OutputTokens + retry.OutputTokens,
            2, reasoning is not null);
    }

    private sealed record CallResult(string? Text, int InputTokens, int OutputTokens, long ReasoningTokens);
}
