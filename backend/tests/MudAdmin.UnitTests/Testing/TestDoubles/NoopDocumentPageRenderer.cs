using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.UnitTests.Testing.TestDoubles;

/// <summary>
/// 页面渲染桩：用例不涉及整页识别时用它占据端口，始终返回空集合
/// （抽取器据此把页面归入不可读，不会触发任何真实渲染开销）。
/// <para>流式与批量都实现：新端口的两个方法共用同一份空实现，避免每个用例各写一遍。</para>
/// </summary>
internal sealed class NoopDocumentPageRenderer : IDocumentPageRenderer
{
    /// <inheritdoc />
    public async IAsyncEnumerable<DocumentPageImage> RenderPagesAsync(ReadOnlyMemory<byte> content,
        IReadOnlyList<int> pages, int dpi,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
        IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DocumentPageImage>>([]);
}
