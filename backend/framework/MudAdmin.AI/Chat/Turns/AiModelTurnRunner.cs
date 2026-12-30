using System.Diagnostics;
using System.Runtime.CompilerServices;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 流打开结果：<see cref="Enumerator"/> 为空表示没有任何增量（空回复）；
/// <see cref="Exception"/> 非空表示首帧前失败（引擎据此决定单层降级）。
/// <see cref="RawEnumerator"/> 由引擎随事件枚举器一并释放，避免底层迭代器泄漏。
/// </summary>
internal sealed record AiModelStreamSession(
    IAsyncEnumerator<AiModelStreamEvent>? Enumerator,
    IAsyncDisposable? RawEnumerator,
    Exception? Exception);

/// <summary>
/// 模型执行器（MAF 围栏）：创建智能体与无状态会话，把 MAF 响应归一化为
/// <see cref="AiModelStreamEvent"/> / <see cref="AiModelRunResult"/>；流预取首帧以区分
/// 「首字节前失败」（可降级）与「用户取消」（直接上抛）。
/// </summary>
internal sealed partial class AiModelTurnRunner(
    AiAgentFactory agentFactory,
    IAiUsageRecorder usageRecorder,
    ILogger<AiModelTurnRunner> logger) : IAiModelTurnRunner
{
    /// <summary>非流式调用：一次拿到完整回答、思考原文与 token 用量。</summary>
    public async Task<AiModelRunResult> InvokeAsync(AiTurnAttemptPlan plan, CancellationToken ct)
    {
        var response = await RunCoreAsync(plan.Model, plan.Tools, plan.Instructions, plan.Messages,
            plan.EffectiveParameters, responseFormat: null, BuildPlanGuard(plan), ct).ConfigureAwait(false);
        var usage = MessageUsage(response.Messages);
        var traces = plan.Preparation.AutoRun is null ? null : ExtractToolCallTraces(response);
        return new AiModelRunResult(PickAnswer(response), PickReasoning(response.Messages),
            usage.InputTokens, usage.OutputTokens, traces);
    }

    /// <summary>无工具独立模型调用（终答合成兜底）：关闭步骤守卫与工具循环。</summary>
    public Task<AiModelRunResult> InvokeWithoutToolsAsync(AiModelDescriptor model, string? instructions,
        IReadOnlyList<ChatMessage> messages, int maxOutputTokens, CancellationToken ct)
        => InvokeAsync(model, [], instructions, messages,
            new AiAgentModelParameters(MaxOutputTokens: Math.Max(256, maxOutputTokens)),
            responseFormat: null, includeToolCallTraces: false, ct);

    /// <summary>检索场景无工具调用（编译证据探测）：用量按检索场景独立记录，不占对话预扣与用量行。</summary>
    public async Task<AiModelRunResult> InvokeRetrievalSceneAsync(AiModelDescriptor model, long userId,
        string? instructions, IReadOnlyList<ChatMessage> messages, int maxOutputTokens, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            var result = await InvokeWithoutToolsAsync(model, instructions, messages, maxOutputTokens, ct)
                .ConfigureAwait(false);
            await RecordSceneUsageSafelyAsync(userId, model, startedAt, result.InputTokens, result.OutputTokens,
                success: true, CancellationToken.None).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            await RecordSceneUsageSafelyAsync(userId, model, startedAt, 0, 0, success: false, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
    }

    private async Task RecordSceneUsageSafelyAsync(long userId, AiModelDescriptor model, long startedAt,
        int inputTokens, int outputTokens, bool success, CancellationToken ct)
    {
        try
        {
            await usageRecorder.RecordAsync(userId, model.ModelKey, model.ModelName, AiUsageScenes.Retrieval,
                startedAt, inputTokens, outputTokens, success, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.LogSceneUsageFailed(logger, ex, model.ModelKey);
        }
    }

    private static AiRunGuardOptions BuildPlanGuard(AiTurnAttemptPlan plan)
        => new()
        {
            ModelKey = plan.Model.ModelKey,
            MaxModelSteps = plan.AttemptScope.MaxModelSteps,
            EnableStepGuard = plan.Tools.Count > 0,
            ForceFirstRetrieval = plan.AttemptScope.ForcedFirstRetrieval,
            RunHandle = plan.AttemptScope.Run
        };

    /// <summary>
    /// 按显式入参执行一次非流式模型调用（节点端口复用同一 MAF 围栏，避免第二套构造逻辑）。
    /// </summary>
    public async Task<AiModelRunResult> InvokeAsync(AiModelDescriptor model, IReadOnlyList<AITool> tools,
        string? instructions, IReadOnlyList<ChatMessage> messages, AiAgentModelParameters? parameters = null,
        ChatResponseFormat? responseFormat = null, bool includeToolCallTraces = false, CancellationToken ct = default)
    {
        var response = await RunCoreAsync(model, tools, instructions, messages, parameters, responseFormat, null, ct)
            .ConfigureAwait(false);
        var usage = MessageUsage(response.Messages);
        var traces = includeToolCallTraces ? ExtractToolCallTraces(response) : null;
        return new AiModelRunResult(PickAnswer(response), PickReasoning(response.Messages),
            usage.InputTokens, usage.OutputTokens, traces);
    }

    private async Task<AgentResponse> RunCoreAsync(AiModelDescriptor model, IReadOnlyList<AITool> tools,
        string? instructions, IReadOnlyList<ChatMessage> messages, AiAgentModelParameters? parameters,
        ChatResponseFormat? responseFormat, AiRunGuardOptions? guardOptions, CancellationToken ct)
    {
        var agent = agentFactory.Create(model, tools, instructions, parameters, responseFormat, guardOptions);
        var session = await agent.CreateSessionAsync(ct).ConfigureAwait(false);
        return await agent.RunAsync(messages, session, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary>打开流式调用并预取首个增量，把首帧前失败抽成可判断结果。</summary>
    public Task<AiModelStreamSession> OpenStreamAsync(AiTurnAttemptPlan plan, CancellationToken ct)
        => OpenStreamCoreAsync(plan.Model, plan.Tools, plan.Instructions, plan.Messages,
            plan.EffectiveParameters, responseFormat: null, BuildPlanGuard(plan), ct);

    /// <summary>按显式入参打开流式调用（节点端口与整轮链路共用同一归一化口径）。</summary>
    public Task<AiModelStreamSession> OpenStreamAsync(AiModelDescriptor model, IReadOnlyList<AITool> tools,
        string? instructions, IReadOnlyList<ChatMessage> messages, AiAgentModelParameters? parameters = null,
        ChatResponseFormat? responseFormat = null, CancellationToken ct = default)
        => OpenStreamCoreAsync(model, tools, instructions, messages, parameters, responseFormat, null, ct);

    private async Task<AiModelStreamSession> OpenStreamCoreAsync(AiModelDescriptor model,
        IReadOnlyList<AITool> tools, string? instructions, IReadOnlyList<ChatMessage> messages,
        AiAgentModelParameters? parameters, ChatResponseFormat? responseFormat,
        AiRunGuardOptions? guardOptions, CancellationToken ct)
    {
        var agent = agentFactory.Create(model, tools, instructions, parameters, responseFormat, guardOptions);
        var session = await agent.CreateSessionAsync(ct).ConfigureAwait(false);
        IAsyncEnumerator<AgentResponseUpdate>? raw = null;
        IAsyncEnumerator<AiModelStreamEvent>? events = null;
        try
        {
            raw = agent
                .RunStreamingAsync(messages, session, cancellationToken: ct)
                .GetAsyncEnumerator(ct);
            events = IterateAsync(raw, ct).GetAsyncEnumerator(ct);

            // 预取首帧：MoveNextAsync 抛错说明首帧前失败，两个枚举器都要释放；
            // 是否为空回复由引擎按 Current/后续事件自然处理，无需额外标记
            await events.MoveNextAsync();
            return new AiModelStreamSession(events, raw, null);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // 上游超时通常表现为 TaskCanceledException（ct 未取消）：与连接/5xx 同类，
            // 应交给调用方做“首帧前单层降级”，而不是当成用户中止直接失败。
            await DisposeQuietlyAsync(events);
            await DisposeQuietlyAsync(raw);

            return new AiModelStreamSession(null, null, ex);
        }
        catch (OperationCanceledException)
        {
            await DisposeQuietlyAsync(events);
            await DisposeQuietlyAsync(raw);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await DisposeQuietlyAsync(events);
            await DisposeQuietlyAsync(raw);

            return new AiModelStreamSession(null, null, ex);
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

    internal static string PickAnswer(AgentResponse response)
        => response.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text
           ?? response.Text;

    /// <summary>提取本轮工具调用轨迹：按调用顺序配对 FunctionCall/FunctionResult；结果摘要截断防单行膨胀。</summary>
    private static List<AiToolCallTrace>? ExtractToolCallTraces(AgentResponse response)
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

    internal static string? PickReasoning(IEnumerable<ChatMessage> messages)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var message in messages)
        {
            builder.Append(ExtractReasoning(message.Contents));
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    internal static (int InputTokens, int OutputTokens) MessageUsage(IEnumerable<ChatMessage> messages)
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

    private static async ValueTask DisposeQuietlyAsync<T>(IAsyncEnumerator<T>? enumerator)
    {
        if (enumerator is null)
        {
            return;
        }

        try
        {
            await enumerator.DisposeAsync();
        }
        catch
        {
            // 清理失败由引擎收尾日志统一记录，此处不改变降级判定
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "检索场景模型用量写入失败（模型 {ModelKey}），忽略")]
        public static partial void LogSceneUsageFailed(ILogger logger, Exception exception, string modelKey);
    }
}
