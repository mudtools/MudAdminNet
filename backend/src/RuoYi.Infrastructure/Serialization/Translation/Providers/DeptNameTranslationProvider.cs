using FreeSql;

using RuoYi.Domain.System;
using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Translation.Providers;

/// <summary>部门ID → 部门名称（对应源 DeptNameTranslationImpl，TransConstant.DEPT_ID_TO_NAME）</summary>
public sealed class DeptNameTranslationProvider(IFreeSql fsql) : IdLookupTranslationProvider
{
    /// <inheritdoc />
    public override string TypeKey => TranslationType.DEPT_ID_TO_NAME.ToKey();

    /// <inheritdoc />
    protected override async Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct)
    {
        var idArray = ids as long[] ?? [.. ids];
        var rows = await fsql.Select<SysDept>()
            .Where(a => idArray.Contains(a.DeptId))
            .ToListAsync(a => new KeyValuePair<long, string?>(a.DeptId, a.DeptName), ct);
        return rows.ToDictionary(a => a.Key, a => a.Value);
    }
}
