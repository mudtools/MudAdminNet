using System.Runtime.CompilerServices;

using Microsoft.Extensions.Logging;

using MudAdmin.AI.Chat.Turns;
using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 节点流式累加器：汇总上游增量 usage 与正文字符数，未上报用量时按字符估算回退，
/// 模型端口与智能体端口共用同一口径，避免两处流循环各自漂移。
/// </summary>
internal sealed partial class AiNodeStreamAccumulator(
    string nodeId,
    int promptCharacters,
    ILogger logger)
{
    private int _inputTokens;
    private int _outputTokens;
    private int _answerChars;
    private bool _sawUsage;

    /// <summary>消费一帧：usage 帧只累加并返回 null（不下传），其余非空帧累计正文字符后原样返回。</summary>
    public AiNodeStreamFrame? Accept(AiNodeStreamFrame? frame)
    {
        if (frame?.Usage is { } usage)
        {
            // 上游 UsageContent 为增量口径，多帧必须累加；覆盖会少算并击穿 token 预算
            _sawUsage = true;
            _inputTokens += usage.InputTokens;
            _outputTokens += usage.OutputTokens;
            return null;
        }

        if (frame is not null && !string.IsNullOrEmpty(frame.Delta))
        {
            _answerChars += frame.Delta.Length;
        }

        return frame;
    }

    /// <summary>终帧：未上报用量时回退估算并告警，避免静默记 0 击穿预算。</summary>
    public AiNodeStreamFrame Complete()
    {
        if (!_sawUsage)
        {
            Log.LogUsageMissing(logger, nodeId);
            _inputTokens = AiNodeStreamSessions.EstimateTokens(promptCharacters);
            _outputTokens = AiNodeStreamSessions.EstimateTokens(_answerChars);
        }

        return new AiNodeStreamFrame(string.Empty, Done: true,
            Usage: new AiNodeUsage(_inputTokens, _outputTokens));
    }

    /// <summary>共享流泵：逐帧累加并按原顺序下发正文帧，正常结束补终帧，异常路径统一释放会话。</summary>
    public static async IAsyncEnumerable<AiNodeStreamFrame> DrainAsync(AiModelStreamSession session,
        string nodeId, int promptCharacters, ILogger logger,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var accumulator = new AiNodeStreamAccumulator(nodeId, promptCharacters, logger);
        var enumerator = session.Enumerator;
        if (enumerator is null)
        {
            yield break;
        }

        try
        {
            while (await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                var yielded = accumulator.Accept(AiNodeStreamSessions.Map(enumerator.Current));
                if (yielded is not null)
                {
                    yield return yielded;
                }
            }

            yield return accumulator.Complete();
        }
        finally
        {
            await AiNodeStreamSessions.DisposeQuietlyAsync(session).ConfigureAwait(false);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "节点流式调用未上报用量，已按字符估算回退（不静默记 0）：nodeId={NodeId}")]
        public static partial void LogUsageMissing(ILogger logger, string nodeId);
    }
}
