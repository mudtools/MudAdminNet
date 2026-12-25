using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Chat;

/// <summary>
/// 内容掩码直通实现（默认）：业务敏感词的规则快照与豁免口径由 Web 宿主持有，
/// 执行端（JobWorker）没有敏感词语义，注册本实现保证对话链路在任何组合根都可解析。
/// Web 宿主在 <c>AddMudAdminSensitiveTerms</c> 中用真实实现覆盖本注册。
/// </summary>
public sealed class NoOpAiContentMasker : IAiContentMasker
{
    public static readonly NoOpAiContentMasker Instance = new();

    public Task<string> MaskAsync(string content, CancellationToken ct = default)
        => Task.FromResult(content);

    public Task<IAiStreamingMask> StartAsync(CancellationToken ct = default)
        => Task.FromResult<IAiStreamingMask>(NoOpStreamingMask.Instance);

    private sealed class NoOpStreamingMask : IAiStreamingMask
    {
        public static readonly NoOpStreamingMask Instance = new();

        public string Push(string delta) => delta;

        public string Flush() => string.Empty;
    }
}
