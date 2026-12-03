using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Translation.Providers;

/// <summary>OSS ID → 访问 URL（对应源 OssUrlTranslationImpl，TransConstant.OSS_ID_TO_URL）</summary>
public sealed class OssUrlTranslationProvider(
    ITranslationLookupStore store,
    ICacheStore cache,
    IOptions<TranslationCacheOptions> options,
    ILogger<OssUrlTranslationProvider> logger)
    : IdLookupTranslationProvider(cache, options, logger)
{
    /// <inheritdoc />
    public override string TypeKey => TranslationType.OssIdToUrl.ToKey();

    /// <inheritdoc />
    protected override Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct)
        => store.GetOssUrlsAsync(ids, ct);
}
