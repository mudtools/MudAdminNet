using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes;

/// <summary>
/// 节点流式执行共享管道：增量帧实时转发、正文就地聚合、done 帧取累计用量，
/// 端口未给用量时按预估回退，最后结算配额并返回节点结果。
/// <para>LLM 与 Agent 节点共用同一口径，避免流式语义在处理器间漂移。</para>
/// </summary>
internal static class AiNodeStreamPump
{
    public static async Task<AiNodeExecutionData> PumpAsync(AiNodeExecutionContext context,
        AiNodePorts ports, AiNodeQuotaLease lease, string modelKey, int estimatedInputTokens,
        IAsyncEnumerable<AiNodeStreamFrame> stream, CancellationToken ct)
    {
        var answer = new System.Text.StringBuilder();
        var inputTokens = 0;
        var outputTokens = 0;

        await foreach (var frame in stream.ConfigureAwait(false))
        {
            await context.ForwardAsync(frame, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(frame.Delta))
            {
                answer.Append(frame.Delta);
            }

            // 端口只在 done 帧给出本节点累计用量（上游增量的累加结果）；中间帧不参与取值
            if (frame.Done && frame.Usage is { } usage)
            {
                inputTokens = usage.InputTokens;
                outputTokens = usage.OutputTokens;
            }
        }

        // 防御性回退：端口未给出用量时不静默记 0（端口层已告警）
        if (inputTokens == 0 && outputTokens == 0)
        {
            inputTokens = Math.Max(1, estimatedInputTokens);
            outputTokens = AiNodeExecutionContext.EstimateInputTokens(answer.Length);
        }

        await ports.Quota.CommitAsync(lease, Math.Max(0, outputTokens), ct).ConfigureAwait(false);
        return new AiNodeExecutionData(answer.ToString(), modelKey, inputTokens, outputTokens);
    }
}
