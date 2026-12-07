using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.UnitTests.TestDoubles;

/// <summary>
/// 页面渲染桩：用例不涉及整页识别时用它占据端口，始终返回空集合
/// （抽取器据此把页面归入不可读，不会触发任何真实渲染开销）。
/// </summary>
internal sealed class NoopDocumentPageRenderer : IDocumentPageRenderer
{
    public Task<IReadOnlyList<DocumentPageImage>> RenderAsync(ReadOnlyMemory<byte> content,
        IReadOnlyList<int> pages, int dpi, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<DocumentPageImage>>([]);
}
