using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Translation.Providers;

/// <summary>部门ID → 部门名称（对应源 DeptNameTranslationImpl，TransConstant.DEPT_ID_TO_NAME）</summary>
public sealed class DeptNameTranslationProvider(
    ITranslationLookupStore store,
    ICacheStore cache,
    IOptions<TranslationCacheOptions> options,
    ILogger<DeptNameTranslationProvider> logger)
    : IdLookupTranslationProvider(cache, options, logger)
{
    /// <inheritdoc />
    public override string TypeKey => TranslationType.DeptIdToName.ToKey();

    /// <inheritdoc />
    protected override Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct)
        => store.GetDeptNamesAsync(ids, ct);
}
