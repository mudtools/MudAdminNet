using MudAdmin.AI.Chat.Turns;

using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.AI.Orchestration;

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
