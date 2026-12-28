using System.Runtime.CompilerServices;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 节点模型端口：单次模型调用，不进入整轮对话引擎的工具循环；降级与配额由执行器在上层裁决。
/// </summary>
internal sealed class AiNodeModelInvokerAdapter(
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

        var promptCharacters = request.SystemInstruction.Length
            + request.Messages.Sum(static message => message.Content.Length);
        await foreach (var frame in AiNodeStreamAccumulator.DrainAsync(session, request.Call.NodeId,
            promptCharacters, logger, ct).ConfigureAwait(false))
        {
            yield return frame;
        }
    }
}
