using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Documents.Extraction.Regions;

/// <summary>
/// 区域语义描述的作用域适配器：抽取链路是单例，描述器与配额预扣是 Scoped，
/// 因此由本类型按页创建作用域并解析一次 <see cref="IDocumentRegionDescriber"/>，不向调用方暴露 provider。
/// </summary>
internal sealed class DocumentRegionDescriberAdapter(IServiceScopeFactory scopeFactory) : IPdfRegionDescriber
{
    public IPdfRegionDescribeSession? OpenSession()
    {
        var scope = scopeFactory.CreateScope();
        var describer = scope.ServiceProvider.GetService<IDocumentRegionDescriber>();
        if (describer is null)
        {
            scope.Dispose();
            return null;
        }
        return new DescribeSession(scope, describer);
    }

    private sealed class DescribeSession(IServiceScope scope, IDocumentRegionDescriber describer)
        : IPdfRegionDescribeSession
    {
        public Task<string?> DescribeAsync(ReadOnlyMemory<byte> regionImage, string? modelKey,
            string? hint = null, CancellationToken ct = default)
            => describer.DescribeAsync(regionImage, modelKey, hint, ct);

        public void Dispose() => scope.Dispose();
    }
}
