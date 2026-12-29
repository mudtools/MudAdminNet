using MudAdmin.Application.AI.Ports;

namespace MudAdmin.AI.Orchestration;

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
