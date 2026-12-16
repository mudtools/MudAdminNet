using System.Runtime.CompilerServices;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Ai.Chat.Turns;

/// <summary>
/// 流打开结果：<see cref="HasCurrent"/>=false 表示没有任何增量（空回复）；
/// <see cref="Exception"/> 非空表示首帧前失败（引擎据此决定单层降级）。
/// <see cref="RawEnumerator"/> 由引擎随事件枚举器一并释放，避免底层迭代器泄漏。
/// </summary>
internal sealed record AiModelStreamSession(
    IAsyncEnumerator<AiModelStreamEvent>? Enumerator,
    IAsyncDisposable? RawEnumerator,
    bool HasCurrent,
    Exception? Exception);

/// <summary>
/// 模型执行器（MAF 围栏）：创建智能体与无状态会话，把 MAF 响应归一化为
/// <see cref="AiModelStreamEvent"/> / <see cref="AiModelRunResult"/>；流预取首帧以区分
/// 「首字节前失败」（可降级）与「用户取消」（直接上抛）。
/// </summary>
internal sealed class AiModelTurnRunner(AiAgentFactory agentFactory) : IAiModelTurnRunner
{
    /// <summary>非流式调用：一次拿到完整回答、思考原文与 token 用量。</summary>
    public async Task<AiModelRunResult> InvokeAsync(AiTurnAttemptPlan plan, CancellationToken ct)
    {
        var agent = agentFactory.Create(plan.Model, plan.Tools, plan.Instructions);
        var session = await agent.CreateSessionAsync(ct);
        var response = await agent.RunAsync(plan.Messages, session, cancellationToken: ct);

        var usage = MessageUsage(response.Messages);
        var traces = plan.Preparation.AutoRun is null ? null : ExtractToolCallTraces(response);
        return new AiModelRunResult(PickAnswer(response), PickReasoning(response.Messages),
            usage.InputTokens, usage.OutputTokens, traces);
    }

    /// <summary>打开流式调用并预取首个增量，把首帧前失败抽成可判断结果。</summary>
    public async Task<AiModelStreamSession> OpenStreamAsync(AiTurnAttemptPlan plan, CancellationToken ct)
    {
        var agent = agentFactory.Create(plan.Model, plan.Tools, plan.Instructions);
        var session = await agent.CreateSessionAsync(ct);
        IAsyncEnumerator<AgentResponseUpdate>? raw = null;
        try
        {
            raw = agent
                .RunStreamingAsync(plan.Messages, session, cancellationToken: ct)
                .GetAsyncEnumerator(ct);
            var events = IterateAsync(raw, ct).GetAsyncEnumerator(ct);

            // 只有一个 update 的极端情况也要能下发：HasCurrent 标记而非“移动后就绪”
            if (!await events.MoveNextAsync())
            {
                return new AiModelStreamSession(events, raw, false, null);
            }

            return new AiModelStreamSession(events, raw, true, null);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // 上游超时通常表现为 TaskCanceledException（ct 未取消）：与连接/5xx 同类，
            // 应交给调用方做“首帧前单层降级”，而不是当成用户中止直接失败。
            if (raw is not null)
            {
                await DisposeQuietlyAsync(raw);
            }

            return new AiModelStreamSession(null, null, false, ex);
        }
        catch (OperationCanceledException)
        {
            if (raw is not null)
            {
                await DisposeQuietlyAsync(raw);
            }

            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (raw is not null)
            {
                await DisposeQuietlyAsync(raw);
            }

            return new AiModelStreamSession(null, null, false, ex);
        }
    }

    /// <summary>把 MAF 更新流归一化为内部事件流（工具阶段 → 思考 → 正文 → 用量）。</summary>
    private static async IAsyncEnumerable<AiModelStreamEvent> IterateAsync(
        IAsyncEnumerator<AgentResponseUpdate> enumerator,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        while (await enumerator.MoveNextAsync().ConfigureAwait(false))
        {
            var current = enumerator.Current;
            foreach (var content in current.Contents)
            {
                if (content is FunctionCallContent call)
                {
                    yield return new AiModelToolStarted(call.CallId, call.Name);
                }
                else if (content is FunctionResultContent result)
                {
                    // 结果内容不携带工具名，展示名由引擎在 callId 上回填
                    yield return new AiModelToolCompleted(result.CallId);
                }
            }

            var reasoningDelta = ExtractReasoning(current.Contents);
            if (reasoningDelta.Length > 0)
            {
                yield return new AiModelReasoningDelta(reasoningDelta);
            }

            if (!string.IsNullOrEmpty(current.Text))
            {
                yield return new AiModelTextDelta(current.Text);
            }

            foreach (var usage in current.Contents.OfType<UsageContent>())
            {
                yield return new AiModelUsage(
                    (int)(usage.Details.InputTokenCount ?? 0),
                    (int)(usage.Details.OutputTokenCount ?? 0));
            }
        }
    }

    /// <summary>单帧归一化（供测试与批处理复用）。</summary>
    internal static IEnumerable<AiModelStreamEvent> Normalize(AgentResponseUpdate update)
    {
        foreach (var content in update.Contents)
        {
            if (content is FunctionCallContent call)
            {
                yield return new AiModelToolStarted(call.CallId, call.Name);
            }
            else if (content is FunctionResultContent result)
            {
                yield return new AiModelToolCompleted(result.CallId);
            }
        }

        var reasoningDelta = ExtractReasoning(update.Contents);
        if (reasoningDelta.Length > 0)
        {
            yield return new AiModelReasoningDelta(reasoningDelta);
        }

        if (!string.IsNullOrEmpty(update.Text))
        {
            yield return new AiModelTextDelta(update.Text);
        }

        foreach (var usage in update.Contents.OfType<UsageContent>())
        {
            yield return new AiModelUsage(
                (int)(usage.Details.InputTokenCount ?? 0),
                (int)(usage.Details.OutputTokenCount ?? 0));
        }
    }

    private static string PickAnswer(AgentResponse response)
        => response.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text
           ?? response.Text;

    /// <summary>提取本轮工具调用轨迹：按调用顺序配对 FunctionCall/FunctionResult；结果摘要截断防单行膨胀。</summary>
    private static IReadOnlyList<AiToolCallTrace>? ExtractToolCallTraces(AgentResponse response)
    {
        var order = new List<string>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var results = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var message in response.Messages)
        {
            foreach (var content in message.Contents)
            {
                if (content is FunctionCallContent call && !string.IsNullOrWhiteSpace(call.CallId))
                {
                    if (names.TryAdd(call.CallId, string.IsNullOrWhiteSpace(call.Name) ? "tool" : call.Name))
                    {
                        order.Add(call.CallId);
                    }
                }
                else if (content is FunctionResultContent result && !string.IsNullOrWhiteSpace(result.CallId))
                {
                    results[result.CallId] = TruncateTrace(result.Result);
                }
            }
        }

        return order.Count == 0
            ? null
            : order.Select(callId => new AiToolCallTrace(names[callId], results.GetValueOrDefault(callId))).ToList();
    }

    private static string? TruncateTrace(object? value)
    {
        if (value is null)
        {
            return null;
        }

        var text = value.ToString();
        return string.IsNullOrEmpty(text) || text.Length <= 500 ? text : text[..500];
    }

    /// <summary>提取思考内容（只识别框架原生 <see cref="TextReasoningContent"/>，不解析自定义协议）。</summary>
    private static string ExtractReasoning(IEnumerable<AIContent> contents)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var content in contents)
        {
            if (content is TextReasoningContent { Text.Length: > 0 } reasoning)
            {
                builder.Append(reasoning.Text);
            }
        }

        return builder.ToString();
    }

    private static string? PickReasoning(IEnumerable<ChatMessage> messages)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var message in messages)
        {
            builder.Append(ExtractReasoning(message.Contents));
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    private static (int InputTokens, int OutputTokens) MessageUsage(IEnumerable<ChatMessage> messages)
    {
        var input = 0;
        var output = 0;
        foreach (var message in messages)
        {
            foreach (var content in message.Contents.OfType<UsageContent>())
            {
                input += (int)(content.Details.InputTokenCount ?? 0);
                output += (int)(content.Details.OutputTokenCount ?? 0);
            }
        }

        return (input, output);
    }

    private static async ValueTask DisposeQuietlyAsync(IAsyncEnumerator<AgentResponseUpdate> enumerator)
    {
        try
        {
            await enumerator.DisposeAsync();
        }
        catch
        {
            // 清理失败由引擎收尾日志统一记录，此处不改变降级判定
        }
    }
}
