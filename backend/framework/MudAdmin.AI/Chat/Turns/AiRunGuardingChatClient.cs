using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 内层运行护栏装饰器：位于函数调用循环之内，按真实模型请求次数计步。
/// 超步后克隆选项去工具并下发收口指令；首次强制检索在配对完成的检索结果出现后释放。
/// 所有修改只作用于 <see cref="ChatOptions.Clone"/> 副本，不污染调用方原始工具集。
/// </summary>
internal sealed class AiRunGuardingChatClient(
    IChatClient innerClient,
    AiRunGuardOptions guardOptions) : DelegatingChatClient(innerClient)
{
    private readonly AiRunGuardOptions _guard = guardOptions;
    private readonly object _gate = new();
    private int _modelSteps;

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var (effectiveMessages, effectiveOptions) = ApplyGuard(messages, options);
        return base.GetResponseAsync(effectiveMessages, effectiveOptions, cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var (effectiveMessages, effectiveOptions) = ApplyGuard(messages, options);
        return base.GetStreamingResponseAsync(effectiveMessages, effectiveOptions, cancellationToken);
    }

    private (IReadOnlyList<ChatMessage> Messages, ChatOptions Options) ApplyGuard(
        IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var originalMessages = messages as IReadOnlyList<ChatMessage> ?? messages.ToArray();
        var cloned = options?.Clone() ?? new ChatOptions();
        var hasTools = options?.Tools is { Count: > 0 };

        // 待追加输入：在下一个模型步边界把队列内全部内容按入队顺序合并进消息副本
        // （每条独立 user 消息），已消费不重复；已请求停止时不再注入，语义与收口互斥。
        var effectiveMessages = originalMessages;
        var runHandle = _guard.RunHandle;
        if (runHandle is not null && !runHandle.IsStopRequested)
        {
            var injected = new List<ChatMessage>();
            while (runHandle.TryDequeuePendingInput(out var pending))
            {
                injected.Add(new ChatMessage(ChatRole.User, pending));
            }

            if (injected.Count > 0)
            {
                effectiveMessages = [.. originalMessages, .. injected];
            }
        }

        // 显式空工具调用（如无工具合成兜底）不启用步骤守卫
        if (!_guard.EnableStepGuard || !hasTools)
        {
            return (effectiveMessages, cloned);
        }

        // graceful 停止：在下一个模型步前消费一次信号，克隆副本去工具并追加收口指令；
        // immediate 由引擎链接的取消源中断在途调用，不在护栏内改语义。
        var stopClosing = runHandle?.TryConsumeGracefulStop() == true
            ? "已收到停止指令，请基于已有上下文给出最终答案，不再调用工具"
            : null;

        int step;
        lock (_gate)
        {
            step = ++_modelSteps;
        }

        if (stopClosing is not null || step > Math.Max(1, _guard.MaxModelSteps))
        {
            cloned.Tools = [];
            cloned.ToolMode = ChatToolMode.Auto;
            var closing = new List<ChatMessage>(effectiveMessages.Count + 1);
            closing.AddRange(effectiveMessages);
            closing.Add(new ChatMessage(ChatRole.System, stopClosing
                ?? "已达步骤上限，必须基于已有信息给出最终答案，不得再调用工具"));
            AiChatMetrics.OnModelStepLimit(_guard.ModelKey);
            return (closing, cloned);
        }

        if (_guard.ForceFirstRetrieval && HasForcedTool(cloned) && !HasCompletedToolResult(originalMessages))
        {
            cloned.ToolMode = ChatToolMode.RequireSpecific(_guard.ForcedFirstToolName);
        }

        return (effectiveMessages, cloned);
    }

    private bool HasForcedTool(ChatOptions options)
        => options.Tools?.Any(tool => string.Equals(tool.Name, _guard.ForcedFirstToolName,
            StringComparison.Ordinal)) == true;

    private bool HasCompletedToolResult(IReadOnlyList<ChatMessage> messages)
    {
        var lastUserIndex = -1;
        for (var i = messages.Count - 1; i >= 0; i--)
        {
            if (messages[i].Role == ChatRole.User)
            {
                lastUserIndex = i;
                break;
            }
        }

        var calledIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var message in messages.Skip(lastUserIndex + 1))
        {
            foreach (var call in message.Contents.OfType<FunctionCallContent>())
            {
                if (string.Equals(call.Name, _guard.ForcedFirstToolName, StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(call.CallId))
                {
                    calledIds.Add(call.CallId);
                }
            }
        }

        if (calledIds.Count == 0)
        {
            return false;
        }

        foreach (var message in messages.Skip(lastUserIndex + 1))
        {
            foreach (var result in message.Contents.OfType<FunctionResultContent>())
            {
                if (!string.IsNullOrWhiteSpace(result.CallId) && calledIds.Contains(result.CallId))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
