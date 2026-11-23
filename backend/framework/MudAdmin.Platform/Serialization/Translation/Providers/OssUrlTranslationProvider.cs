using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Translation.Providers;

/// <summary>OSS ID → 访问 URL（对应源 OssUrlTranslationImpl，TransConstant.OSS_ID_TO_URL）</summary>
public sealed class OssUrlTranslationProvider(
    IFreeSql fsql,
    ICacheStore cache,
    IOptions<TranslationCacheOptions> options,
    ILogger<OssUrlTranslationProvider> logger)
    : IdLookupTranslationProvider(cache, options, logger)
{
    /// <inheritdoc />
    public override string TypeKey => TranslationType.OssIdToUrl.ToKey();

    /// <inheritdoc />
    protected override async Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct)
    {
        var idArray = ids as long[] ?? [.. ids];
        var rows = await fsql.Select<SysOss>()
            .Where(a => idArray.Contains(a.OssId))
            .ToListAsync(a => new KeyValuePair<long, string?>(a.OssId, a.Url), ct);
        return rows.ToDictionary(a => a.Key, a => a.Value);
    }
}
