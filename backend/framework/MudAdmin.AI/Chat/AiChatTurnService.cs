using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Chat;

/// <summary>
/// 对话入口：只做端口适配。graph 模式先经编排分流（发布快照 OrchestrationMode=graph 时由模块接管），
/// 非 graph/总闸关闭回落既有对话引擎；两者共用同一状态机与输出端，仅替换执行体。
/// 流式用单读单写无界 Channel 桥接异步枚举，并以背压许可对齐生产与消费进度；
/// 生产任务异常在消费端以 ExceptionDispatchInfo 原样抛出。
/// </summary>
internal sealed class AiChatTurnService(
    AiTurnEngine engine,
    IAiOrchestrationRunContextProvider orchestrationContexts,
    IAiOrchestrationRunner orchestration) : IAiChatClient, IAiChatStreamClient
{
    /// <inheritdoc />
    public async Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var prepared = await orchestrationContexts.PrepareAsync(request, ct).ConfigureAwait(false);
        if (prepared is not null
            && await orchestration.TryDispatchAsync(request, prepared, ct).ConfigureAwait(false) is { } reply)
        {
            return reply;
        }

        return await engine.RunAsync(request, new AiReplyCollector(), ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(AiChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var prepared = await orchestrationContexts.PrepareAsync(request, ct).ConfigureAwait(false);
        if (prepared is not null
            && await orchestration.TryDispatchStreamAsync(request, prepared, ct).ConfigureAwait(false) is { } dispatch)
        {
            await foreach (var chunk in dispatch.Stream.WithCancellation(ct).ConfigureAwait(false))
            {
                yield return chunk;
            }

            yield break;
        }

        await foreach (var chunk in RunEngineStreamAsync(request, ct).ConfigureAwait(false))
        {
            yield return chunk;
        }
    }

    /// <summary>既有 config 链路流式执行：Channel 桥接 + 背压许可 + 消费端退出联动收尾。</summary>
    private async IAsyncEnumerable<AiChatStreamChunk> RunEngineStreamAsync(AiChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var channel = Channel.CreateUnbounded<AiChatStreamChunk>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
        });
        using var shutdown = new CancellationTokenSource();
        using var registration = ct.Register(() => shutdown.Cancel());
        using var gate = new SemaphoreSlim(1, 1);
        var writer = new AiChunkWriter(channel.Writer, gate);
        Exception? failure = null;

        var runTask = Task.Run(async () =>
        {
            try
            {
                _ = await engine.RunStreamAsync(request, writer, shutdown.Token).ConfigureAwait(false);
                channel.Writer.TryComplete();
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                // 消费端退出或请求取消触发的收尾：引擎已在 finally 保存部分回答并释放预扣
                channel.Writer.TryComplete();
            }
            catch (Exception ex)
            {
                failure = ex;
                channel.Writer.TryComplete();
            }
        }, CancellationToken.None);

        try
        {
            while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (channel.Reader.TryRead(out var chunk))
                {
                    yield return chunk;
                    // 消费端拿到帧后才放行下一帧：提前退出时不会产生「未被消费」的已服务输出
                    gate.Release();
                }
            }

            if (failure is not null)
            {
                ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }
        finally
        {
            // 提前退出（如前端断开）也要等引擎收尾完成，保证部分回答落库与配额归还不丢
            shutdown.Cancel();
            await runTask.ConfigureAwait(false);
        }
    }
}
