using FreeSql;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Translation.Providers;

/// <summary>用户ID → 账号（对应源 UserNameTranslationImpl，TransConstant.USER_ID_TO_NAME）</summary>
public sealed class UserNameTranslationProvider(
    IFreeSql fsql,
    ICacheStore cache,
    IOptions<TranslationCacheOptions> options,
    ILogger<UserNameTranslationProvider> logger)
    : IdLookupTranslationProvider(cache, options, logger)
{
    /// <inheritdoc />
    public override string TypeKey => TranslationType.USER_ID_TO_NAME.ToKey();

    /// <inheritdoc />
    protected override async Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct)
    {
        var idArray = ids as long[] ?? [.. ids];
        var rows = await fsql.Select<SysUser>()
            .Where(a => idArray.Contains(a.UserId))
            .ToListAsync(a => new KeyValuePair<long, string?>(a.UserId, a.UserName), ct);
        return rows.ToDictionary(a => a.Key, a => a.Value);
    }
}
