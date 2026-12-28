using System.Runtime.CompilerServices;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 多轮智能体节点端口：一次节点执行使用独立 MAF 会话，工具授权/护栏/提案复用整轮链路口径，
/// 调用次数上限由 <see cref="AiAutoRunBudget"/> 收敛，超限置 <see cref="AiNodeAgentResult.BudgetExceeded"/>。
/// </summary>
internal sealed class AiNodeAgentRunnerAdapter(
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
        var toolset = await toolsetBuilder.BuildForAgentAsync(request.Call,
            new AiNodeAgentToolsetSpec(request.ToolMode, request.Tools.Select(static tool => tool.Name).ToArray(),
                request.McpServerIds, request.SubAgentIds, request.AllowWriteTools),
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
        var toolset = await toolsetBuilder.BuildForAgentAsync(request.Call,
            new AiNodeAgentToolsetSpec(request.ToolMode, request.Tools.Select(static tool => tool.Name).ToArray(),
                request.McpServerIds, request.SubAgentIds, request.AllowWriteTools),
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

        var promptCharacters = request.SystemInstruction.Length
            + request.Messages.Sum(static message => message.Content.Length);
        await foreach (var frame in AiNodeStreamAccumulator.DrainAsync(session, request.Call.NodeId,
            promptCharacters, logger, ct).ConfigureAwait(false))
        {
            yield return frame;
        }
    }

    private static AiAutoRunBudget BeginRunBudget(AiNodeCallContext call, int maxTurns)
    {
        var budget = new AiAutoRunBudget();
        budget.Begin($"{call.RunId}:{call.NodeId}", Math.Max(1, maxTurns));
        return budget;
    }
}
