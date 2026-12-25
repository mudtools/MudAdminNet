using System.Runtime.CompilerServices;
using System.Text.Json;

using Mediator;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 节点消息互转：role 归一化为 MAF 角色，附件引用按当前用户归属装载为图片/文本内容。
/// </summary>
internal static class AiNodeChatMessages
{
    public static async Task<IReadOnlyList<ChatMessage>> ConvertAsync(IReadOnlyList<AiNodeChatMessage> messages,
        long userId, IAiAttachmentContentLoader attachmentLoader, CancellationToken ct)
    {
        var result = new List<ChatMessage>(messages.Count);
        foreach (var message in messages)
        {
            var role = ToRole(message.Role);
            if (message.Attachments is not { Count: > 0 })
            {
                result.Add(new ChatMessage(role, message.Content));
                continue;
            }

            var references = message.Attachments
                .Select(static reference => new AiChatAttachment(reference.Kind, reference.OssId))
                .ToArray();
            var resolved = await attachmentLoader.LoadAsync(userId, references, ct: ct).ConfigureAwait(false);
            var contents = new List<AIContent>();
            if (!string.IsNullOrEmpty(message.Content))
            {
                contents.Add(new TextContent(message.Content));
            }

            foreach (var item in resolved)
            {
                if (item.Bytes is { Length: > 0 } && !string.IsNullOrEmpty(item.MimeType))
                {
                    contents.Add(new DataContent(item.Bytes, item.MimeType));
                }
                else if (!string.IsNullOrEmpty(item.Text))
                {
                    contents.Add(new TextContent($"[附件 {item.Name}]\n{item.Text}"));
                }

                if (!string.IsNullOrEmpty(item.Note))
                {
                    contents.Add(new TextContent(item.Note));
                }
            }

            result.Add(new ChatMessage(role, contents));
        }

        return result;
    }

    public static ChatRole ToRole(string role) => role switch
    {
        "system" => ChatRole.System,
        "assistant" => ChatRole.Assistant,
        _ => ChatRole.User
    };
}

/// <summary>把结构化输出声明转为框架响应格式；非法 schema 退回自由文本（编译期已校验，此处仅防御）。</summary>
internal static class AiNodeStructuredOutputs
{
    public static ChatResponseFormat? ToResponseFormat(AiNodeStructuredOutput? output)
    {
        if (output is null || string.IsNullOrWhiteSpace(output.SchemaJson))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(output.SchemaJson);
            return ChatResponseFormat.ForJsonSchema(document.RootElement.Clone());
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>模型事件流转节点帧与流资源清理：模型端口与智能体端口共用同一映射口径。</summary>
internal static class AiNodeStreamSessions
{
    /// <summary>按字符数粗估 token（与节点侧估算同量级的保守回退，供应商未上报用量时使用）。</summary>
    public static int EstimateTokens(int characters) => Math.Max(1, characters / 4 + 1);

    public static AiNodeStreamFrame? Map(AiModelStreamEvent update) => update switch
    {
        AiModelTextDelta text => new AiNodeStreamFrame(text.Text),
        AiModelReasoningDelta reasoning => new AiNodeStreamFrame(string.Empty, reasoning.Text),
        AiModelUsage usage => new AiNodeStreamFrame(string.Empty,
            Usage: new AiNodeUsage(usage.InputTokens, usage.OutputTokens)),
        _ => null
    };

    public static async ValueTask DisposeQuietlyAsync(AiModelStreamSession session)
    {
        try
        {
            if (session.Enumerator is not null)
            {
                await session.Enumerator.DisposeAsync().ConfigureAwait(false);
            }

            if (session.RawEnumerator is not null)
            {
                await session.RawEnumerator.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // 清理失败不影响节点结果；由执行器记录节点耗时与异常
        }
    }
}

/// <summary>
/// 节点模型端口：单次模型调用，不进入整轮对话引擎的工具循环；降级与配额由执行器在上层裁决。
/// </summary>
internal sealed partial class AiNodeModelInvokerAdapter(
    IAiModelRegistry modelRegistry,
    AiModelTurnRunner turnRunner,
    ICurrentUser currentUser,
    IAiAttachmentContentLoader attachmentLoader,
    ILogger<AiNodeModelInvokerAdapter> logger) : IAiNodeModelInvoker
{
    /// <inheritdoc />
    public async Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default)
    {
        var model = await modelRegistry.ResolveAsync(request.ModelKey, ct).ConfigureAwait(false);
        var messages = await AiNodeChatMessages.ConvertAsync(request.Messages, currentUser.UserId ?? 0,
            attachmentLoader, ct).ConfigureAwait(false);
        var result = await turnRunner.InvokeAsync(model, [], request.SystemInstruction, messages,
            request.Parameters, AiNodeStructuredOutputs.ToResponseFormat(request.StructuredOutput), ct: ct)
            .ConfigureAwait(false);

        return new AiNodeModelResult(result.Answer, result.Reasoning, result.InputTokens, result.OutputTokens,
            model.ModelKey, DegradedFrom: null, BudgetExceeded: false);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var model = await modelRegistry.ResolveAsync(request.ModelKey, ct).ConfigureAwait(false);
        var messages = await AiNodeChatMessages.ConvertAsync(request.Messages, currentUser.UserId ?? 0,
            attachmentLoader, ct).ConfigureAwait(false);
        var session = await turnRunner.OpenStreamAsync(model, [], request.SystemInstruction, messages,
            request.Parameters, AiNodeStructuredOutputs.ToResponseFormat(request.StructuredOutput), ct)
            .ConfigureAwait(false);

        if (session.Exception is not null)
        {
            await AiNodeStreamSessions.DisposeQuietlyAsync(session).ConfigureAwait(false);
            throw session.Exception;
        }

        if (session.Enumerator is null)
        {
            yield break;
        }

        var inputTokens = 0;
        var outputTokens = 0;
        var sawUsage = false;
        var answerChars = 0;
        try
        {
            while (await session.Enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                var frame = AiNodeStreamSessions.Map(session.Enumerator.Current);
                if (frame?.Usage is { } usage)
                {
                    // 上游 UsageContent 为增量口径，多帧必须累加；覆盖会少算并击穿 token 预算
                    sawUsage = true;
                    inputTokens += usage.InputTokens;
                    outputTokens += usage.OutputTokens;
                }
                else if (frame is not null)
                {
                    if (!string.IsNullOrEmpty(frame.Delta))
                    {
                        answerChars += frame.Delta.Length;
                    }

                    yield return frame;
                }
            }

            if (!sawUsage)
            {
                Log.LogUsageMissing(logger, request.Call.NodeId);
                inputTokens = AiNodeStreamSessions.EstimateTokens(
                    request.SystemInstruction.Length + request.Messages.Sum(static message => message.Content.Length));
                outputTokens = AiNodeStreamSessions.EstimateTokens(answerChars);
            }

            yield return new AiNodeStreamFrame(string.Empty, Done: true,
                Usage: new AiNodeUsage(inputTokens, outputTokens));
        }
        finally
        {
            await AiNodeStreamSessions.DisposeQuietlyAsync(session).ConfigureAwait(false);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "模型流式调用未上报用量，已按字符估算回退（不静默记 0）：nodeId={NodeId}")]
        public static partial void LogUsageMissing(ILogger logger, string nodeId);
    }
}

/// <summary>
/// 多轮智能体节点端口：一次节点执行使用独立 MAF 会话，工具授权/护栏/提案复用整轮链路口径，
/// 调用次数上限由 <see cref="AiAutoRunBudget"/> 收敛，超限置 <see cref="AiNodeAgentResult.BudgetExceeded"/>。
/// </summary>
internal sealed partial class AiNodeAgentRunnerAdapter(
    IAiModelRegistry modelRegistry,
    AiModelTurnRunner turnRunner,
    AiNodeToolsetBuilder toolsetBuilder,
    ICurrentUser currentUser,
    IAiAttachmentContentLoader attachmentLoader,
    ILogger<AiNodeAgentRunnerAdapter> logger) : IAiNodeAgentRunner
{
    /// <inheritdoc />
    public async Task<AiNodeAgentResult> RunAsync(AiNodeAgentRequest request, CancellationToken ct = default)
    {
        var model = await modelRegistry.ResolveAsync(request.ModelKey, ct).ConfigureAwait(false);
        var messages = await AiNodeChatMessages.ConvertAsync(request.Messages, currentUser.UserId ?? 0,
            attachmentLoader, ct).ConfigureAwait(false);
        var runBudget = BeginRunBudget(request.Call, request.MaxTurns);
        var toolset = await toolsetBuilder.BuildAsync(request.Call, request.Tools, request.AllowWriteTools,
            runBudget, ct).ConfigureAwait(false);
        var result = await turnRunner.InvokeAsync(model, toolset.Tools, request.SystemInstruction, messages,
            request.Parameters, AiNodeStructuredOutputs.ToResponseFormat(request.StructuredOutput),
            includeToolCallTraces: true, ct).ConfigureAwait(false);

        return new AiNodeAgentResult(result.Answer, result.Reasoning, result.InputTokens, result.OutputTokens,
            result.ToolCallTraces?.Count ?? 0, model.ModelKey, DegradedFrom: null,
            toolset.Scope.Proposals.TakePending(), runBudget.Exceeded);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<AiNodeStreamFrame> RunStreamAsync(AiNodeAgentRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var model = await modelRegistry.ResolveAsync(request.ModelKey, ct).ConfigureAwait(false);
        var messages = await AiNodeChatMessages.ConvertAsync(request.Messages, currentUser.UserId ?? 0,
            attachmentLoader, ct).ConfigureAwait(false);
        var runBudget = BeginRunBudget(request.Call, request.MaxTurns);
        var toolset = await toolsetBuilder.BuildAsync(request.Call, request.Tools, request.AllowWriteTools,
            runBudget, ct).ConfigureAwait(false);
        var session = await turnRunner.OpenStreamAsync(model, toolset.Tools, request.SystemInstruction, messages,
            request.Parameters, AiNodeStructuredOutputs.ToResponseFormat(request.StructuredOutput), ct)
            .ConfigureAwait(false);

        if (session.Exception is not null)
        {
            await AiNodeStreamSessions.DisposeQuietlyAsync(session).ConfigureAwait(false);
            throw session.Exception;
        }

        if (session.Enumerator is null)
        {
            yield break;
        }

        var inputTokens = 0;
        var outputTokens = 0;
        var sawUsage = false;
        var answerChars = 0;
        try
        {
            while (await session.Enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                var frame = AiNodeStreamSessions.Map(session.Enumerator.Current);
                if (frame?.Usage is { } usage)
                {
                    // 上游 UsageContent 为增量口径，多帧必须累加；覆盖会少算并击穿 token 预算
                    sawUsage = true;
                    inputTokens += usage.InputTokens;
                    outputTokens += usage.OutputTokens;
                }
                else if (frame is not null)
                {
                    if (!string.IsNullOrEmpty(frame.Delta))
                    {
                        answerChars += frame.Delta.Length;
                    }

                    yield return frame;
                }
            }

            if (!sawUsage)
            {
                Log.LogUsageMissing(logger, request.Call.NodeId);
                inputTokens = AiNodeStreamSessions.EstimateTokens(
                    request.SystemInstruction.Length + request.Messages.Sum(static message => message.Content.Length));
                outputTokens = AiNodeStreamSessions.EstimateTokens(answerChars);
            }

            yield return new AiNodeStreamFrame(string.Empty, Done: true,
                Usage: new AiNodeUsage(inputTokens, outputTokens));
        }
        finally
        {
            await AiNodeStreamSessions.DisposeQuietlyAsync(session).ConfigureAwait(false);
        }
    }

    private static AiAutoRunBudget BeginRunBudget(AiNodeCallContext call, int maxTurns)
    {
        var budget = new AiAutoRunBudget();
        budget.Begin($"{call.RunId}:{call.NodeId}", Math.Max(1, maxTurns));
        return budget;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "智能体流式调用未上报用量，已按字符估算回退（不静默记 0）：nodeId={NodeId}")]
        public static partial void LogUsageMissing(ILogger logger, string nodeId);
    }
}

/// <summary>
/// 单工具直调端口：按函数名解析授权工具并用统一护栏执行；写动作产生的待确认提案随结果返回。
/// </summary>
internal sealed class AiToolInvokerAdapter(
    AiNodeToolsetBuilder toolsetBuilder,
    IMediator mediator) : IAiToolInvoker
{
    /// <inheritdoc />
    public async Task<AiToolInvokeResult> InvokeAsync(AiToolInvokeRequest request, CancellationToken ct = default)
    {
        var toolset = await toolsetBuilder.BuildAsync(request.Call,
            [new AiNodeToolSpec(request.Name)], allowWriteTools: true, autoRun: null, ct).ConfigureAwait(false);
        var tool = toolset.Tools.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, request.Name, StringComparison.Ordinal)) as AIFunction;
        if (tool is null)
        {
            throw new AiChatException(AiChatErrorCodes.UpstreamError,
                $"工具「{request.Name}」不可用或当前用户无授权");
        }

        var arguments = ParseArguments(request.ArgumentsJson);
        var result = await tool.InvokeAsync(arguments, ct).ConfigureAwait(false);
        return new AiToolInvokeResult(AsText(result), toolset.Scope.Proposals.TakePending());
    }

    /// <inheritdoc />
    public async Task<AiToolInvokeResult> ConfirmAsync(long proposalId, AiNodeCallContext nodeCall,
        CancellationToken ct = default)
    {
        // 与用户确认端点同一管线：归属校验 + Pending CAS + 执行器按 ToolKey 路由 + 失败回退重试
        var result = await mediator.Send(new ConfirmAiToolActionCommand(proposalId), ct).ConfigureAwait(false);
        var summary = string.IsNullOrEmpty(result.BillCode) ? result.Message : $"{result.Message}（单号 {result.BillCode}）";
        return new AiToolInvokeResult(summary);
    }

    /// <summary>JSON 对象参数转工具入参字典（保留原始 JSON 类型，由函数实现自行反序列化）。</summary>
    internal static AIFunctionArguments ParseArguments(string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return new AIFunctionArguments();
        }

        using var document = JsonDocument.Parse(argumentsJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new AiChatException(AiChatErrorCodes.UpstreamError, "工具入参必须是 JSON 对象");
        }

        var arguments = new AIFunctionArguments();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            arguments[property.Name] = Convert(property.Value);
        }

        return arguments;
    }

    private static object? Convert(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var integer) ? integer : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.Array => element.EnumerateArray().Select(Convert).ToList(),
        JsonValueKind.Object => element.EnumerateObject()
            .ToDictionary(static property => property.Name, static property => Convert(property.Value)),
        _ => null
    };

    private static string AsText(object? result)
    {
        if (result is null)
        {
            return "null";
        }

        if (result is string text)
        {
            return text;
        }

        if (result is JsonElement { ValueKind: JsonValueKind.String } element)
        {
            return element.GetString() ?? string.Empty;
        }

        return JsonSerializer.Serialize(result, JsonDefaults.Web);
    }
}

/// <summary>
/// 节点配额端口：一对一适配既有预扣/归还/结算三段式账本，禁止在节点侧另建本地预扣计数。
/// </summary>
internal sealed class AiNodeQuotaPortAdapter(
    IAiQuotaResolver quotaResolver,
    IAiQuotaReserver quotaReserver,
    IAiUsageStore usageStore,
    IAiModelRegistry modelRegistry,
    ICurrentUser currentUser) : IAiNodeQuotaPort
{
    private static int _sequence;

    /// <inheritdoc />
    public async Task<AiNodeQuotaLease?> ReserveAsync(AiNodeQuotaRequest request, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? 0;
        var limit = await quotaResolver.ResolveAsync(Subject(userId), request.ModelKey, false, ct)
            .ConfigureAwait(false);
        var result = await quotaReserver.TryReserveAsync(userId, request.ModelKey, limit,
            request.EstimatedInputTokens, ct).ConfigureAwait(false);
        if (!result.Allowed)
        {
            return null;
        }

        var leaseId = $"{request.Call.RunId}:{request.Call.NodeId}:{Interlocked.Increment(ref _sequence)}";
        return new AiNodeQuotaLease(leaseId, request.ModelKey, request.EstimatedInputTokens);
    }

    /// <inheritdoc />
    public async Task ReleaseAsync(AiNodeQuotaLease lease, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? 0;
        await quotaReserver.ReleaseAsync(userId, lease.ModelKey, lease.ReservedInputTokens, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task CommitAsync(AiNodeQuotaLease lease, int outputTokens, CancellationToken ct = default)
    {
        if (outputTokens <= 0)
        {
            return;
        }

        var userId = currentUser.UserId ?? 0;
        await quotaReserver.RecordOutputAsync(userId, lease.ModelKey, outputTokens, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AiNodeQuotaSnapshot> SnapshotAsync(AiNodeCallContext context, CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? 0;
        var models = await modelRegistry.ListEnabledAsync(ct).ConfigureAwait(false);
        var model = PickDefault(models);
        if (model is null)
        {
            return new AiNodeQuotaSnapshot(0, 0, 0);
        }

        var limit = await quotaResolver.ResolveAsync(Subject(userId), model.ModelKey, false, ct).ConfigureAwait(false);
        var used = await usageStore.SumTodayTokensAsync(userId, model.ModelKey, ct).ConfigureAwait(false);
        var budget = Math.Max(0, limit.TokenLimit);
        return new AiNodeQuotaSnapshot(used, budget, Math.Max(0, budget - used));
    }

    private static AiModelDescriptor? PickDefault(IReadOnlyList<AiModelDescriptor> models)
    {
        for (var index = 0; index < models.Count; index++)
        {
            if (models[index].IsDefault)
            {
                return models[index];
            }
        }

        return models.Count == 0 ? null : models[0];
    }

    private AiQuotaSubject Subject(long userId)
        => new(userId, currentUser.DeptId, AiTurnToolsetBuilder.RoleIds(currentUser));
}

/// <summary>节点内容脱敏端口：桥接应用层掩码器，避免模块反向引用应用层。</summary>
internal sealed class AiNodeContentMaskPortAdapter(IAiContentMasker masker) : IAiNodeContentMaskPort
{
    /// <inheritdoc />
    public Task<string> MaskAsync(string content, CancellationToken ct = default)
        => masker.MaskAsync(content, ct);

    /// <inheritdoc />
    public async Task<IAiNodeStreamingMask> StartAsync(CancellationToken ct = default)
        => new StreamingMaskAdapter(await masker.StartAsync(ct).ConfigureAwait(false));

    private sealed class StreamingMaskAdapter(IAiStreamingMask inner) : IAiNodeStreamingMask
    {
        /// <inheritdoc />
        public string Push(string delta) => inner.Push(delta);

        /// <inheritdoc />
        public string Flush() => inner.Flush();
    }
}

/// <summary>
/// 编排运行入口占位：模块未装配时保证 AI 宿主可解析端口，所有方法均返回“不接管”，
/// 由 <c>AiOrchestration</c> 模块以 Replace 注册真实实现。
/// </summary>
internal sealed class UnavailableAiOrchestrationRunner : IAiOrchestrationRunner
{
    /// <inheritdoc />
    public Task<AiOrchestrationDispatch?> TryDispatchStreamAsync(AiChatRequest request,
        AiOrchestrationPreparedRun? prepared = null, CancellationToken ct = default)
        => Task.FromResult<AiOrchestrationDispatch?>(null);

    /// <inheritdoc />
    public Task<AiChatReply?> TryDispatchAsync(AiChatRequest request,
        AiOrchestrationPreparedRun? prepared = null, CancellationToken ct = default)
        => Task.FromResult<AiChatReply?>(null);

    /// <inheritdoc />
    public Task<AiOrchestrationPendingSnapshot?> GetPendingSnapshotAsync(long runId,
        CancellationToken ct = default)
        => Task.FromResult<AiOrchestrationPendingSnapshot?>(null);

    /// <inheritdoc />
    public Task<AiOrchestrationResumeResult> ResumeAsync(long runId, AiOrchestrationResumeRequest request,
        CancellationToken ct = default)
        => Task.FromResult(new AiOrchestrationResumeResult(false, runId, "unavailable",
            AiChatErrorCodes.UpstreamError));
}
