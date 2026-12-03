using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Translation.Providers;

/// <summary>用户ID → 账号（对应源 UserNameTranslationImpl，TransConstant.USER_ID_TO_NAME）</summary>
public sealed class UserNameTranslationProvider(
    ITranslationLookupStore store,
    ICacheStore cache,
    IOptions<TranslationCacheOptions> options,
    ILogger<UserNameTranslationProvider> logger)
    : IdLookupTranslationProvider(cache, options, logger)
{
    /// <inheritdoc />
    public override string TypeKey => TranslationType.UserIdToName.ToKey();

    /// <inheritdoc />
    protected override Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct)
        => store.GetUserAccountsAsync(ids, ct);
}
