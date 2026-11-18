using RuoYi.Api.Contracts.Translation;

namespace RuoYi.Infrastructure.Serialization.Translation.Providers;

/// <summary>
/// "ID → 文本"翻译实现基类：一次批量取数（消除逐行查询），
/// 并统一处理逗号分隔多值（源端 assigneeIds 之类的契约）。
/// </summary>
public abstract class IdLookupTranslationProvider : TranslationProviderBase
{
    /// <summary>按 ID 集合一次查询得到"ID → 文本"映射</summary>
    protected abstract Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct);

    /// <inheritdoc />
    public override async Task<string?> TranslateAsync(string source, string? other, CancellationToken ct = default)
        => (await TranslateBatchAsync([source], other, ct)).GetValueOrDefault(source);

    /// <inheritdoc />
    public override async Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(
        IReadOnlyCollection<string> sources, string? other, CancellationToken ct = default)
    {
        var parsed = new Dictionary<string, long[]>(sources.Count, StringComparer.Ordinal);
        var allIds = new HashSet<long>();
        foreach (var source in sources)
        {
            if (parsed.ContainsKey(source))
            {
                continue;
            }
            var ids = TranslationIds.Parse(source);
            parsed[source] = ids;
            foreach (var id in ids)
            {
                allIds.Add(id);
            }
        }

        var values = allIds.Count == 0
            ? new Dictionary<long, string?>()
            : new Dictionary<long, string?>(await LoadAsync(allIds, ct));

        var result = new Dictionary<string, string?>(parsed.Count, StringComparer.Ordinal);
        foreach (var (source, ids) in parsed)
        {
            var text = TranslationIds.Join(ids, values);
            if (!string.IsNullOrEmpty(text))
            {
                result[source] = text;
            }
        }
        return result;
    }
}
