using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Documents.Extraction.Regions;

namespace MudAdmin.UnitTests.Testing.TestDoubles;

/// <summary>
/// 区域语义描述端口替身：可配置是否有会话（无描述器场景返回 null），记录会话开启/释放与描述调用。
/// </summary>
internal sealed class FakeRegionDescriber : IPdfRegionDescriber
{
    /// <summary>是否存在可用会话；设为 false 时 <see cref="OpenSession"/> 返回 null。</summary>
    public bool HasSession { get; set; } = true;

    /// <summary>描述回调：入参为区域提示与模型键，返回描述文本。</summary>
    public Func<string?, string?, Task<string?>>? Handler { get; set; }

    public int OpenSessionCalls { get; private set; }

    public int SessionDisposeCalls { get; private set; }

    public List<string?> Hints { get; } = [];

    public List<string?> Models { get; } = [];

    public IPdfRegionDescribeSession? OpenSession()
    {
        OpenSessionCalls++;
        return HasSession ? new Session(this) : null;
    }

    private sealed class Session(FakeRegionDescriber owner) : IPdfRegionDescribeSession
    {
        public Task<string?> DescribeAsync(ReadOnlyMemory<byte> regionImage, string? modelKey,
            string? hint = null, CancellationToken ct = default)
        {
            owner.Hints.Add(hint);
            owner.Models.Add(modelKey);
            return owner.Handler is null ? Task.FromResult<string?>(null) : owner.Handler(hint, modelKey);
        }

        public void Dispose() => owner.SessionDisposeCalls++;
    }
}
