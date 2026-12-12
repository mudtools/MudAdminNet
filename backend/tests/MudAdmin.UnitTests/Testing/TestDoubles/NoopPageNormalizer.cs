using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.UnitTests.Testing.TestDoubles;

/// <summary>
/// 归一化桩：原样透传（0°、未展平），用于不关心方向/展平的用例。
/// </summary>
internal sealed class NoopPageNormalizer : IDocumentPageNormalizer
{
    public Task<DocumentNormalizedPage> NormalizeAsync(DocumentPageImage page,
        DocumentNormalizationOptions options, CancellationToken ct = default)
        => Task.FromResult(new DocumentNormalizedPage(page, page.PageWidth, page.PageHeight, 0, false));
}
