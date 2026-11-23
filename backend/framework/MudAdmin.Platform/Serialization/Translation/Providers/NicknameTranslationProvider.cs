using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Translation.Providers;

/// <summary>用户ID → 昵称（对应源 NicknameTranslationImpl，TransConstant.USER_ID_TO_NICKNAME）</summary>
public sealed class NicknameTranslationProvider(
    IFreeSql fsql,
    ICacheStore cache,
    IOptions<TranslationCacheOptions> options,
    ILogger<NicknameTranslationProvider> logger)
    : IdLookupTranslationProvider(cache, options, logger)
{
    /// <inheritdoc />
    public override string TypeKey => TranslationType.UserIdToNickname.ToKey();

    /// <inheritdoc />
    protected override async Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct)
    {
        var idArray = ids as long[] ?? [.. ids];
        var rows = await fsql.Select<SysUser>()
            .Where(a => idArray.Contains(a.UserId))
            .ToListAsync(a => new KeyValuePair<long, string?>(a.UserId, a.NickName), ct);
        return rows.ToDictionary(a => a.Key, a => a.Value);
    }
}
