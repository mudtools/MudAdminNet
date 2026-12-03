using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Translation.Providers;

/// <summary>用户ID → 昵称（对应源 NicknameTranslationImpl，TransConstant.USER_ID_TO_NICKNAME）</summary>
public sealed class NicknameTranslationProvider(
    ITranslationLookupStore store,
    ICacheStore cache,
    IOptions<TranslationCacheOptions> options,
    ILogger<NicknameTranslationProvider> logger)
    : IdLookupTranslationProvider(cache, options, logger)
{
    /// <inheritdoc />
    public override string TypeKey => TranslationType.UserIdToNickname.ToKey();

    /// <inheritdoc />
    protected override Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct)
        => store.GetNickNamesAsync(ids, ct);
}
