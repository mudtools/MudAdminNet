using RuoYi.Api.Contracts.Translation;

namespace RuoYi.Infrastructure.Serialization.Translation.Providers;

/// <summary>
/// 翻译实现基类（对应源 TranslationInterface.translationBatch 的兜底实现）。
/// 放在 Infrastructure 而非契约层：批量回落会带来逐值查询，属于实现细节，不应进入零行为的契约层。
/// 新增实现必须重写 <see cref="TranslateBatchAsync"/>（ArchTests 门禁强制，避免静默退化为 N+1）。
/// </summary>
public abstract class TranslationProviderBase : ITranslationProvider
{
    /// <inheritdoc />
    public abstract string TypeKey { get; }

    /// <inheritdoc />
    public abstract Task<string?> TranslateAsync(string source, string? other, CancellationToken ct = default);

    /// <inheritdoc />
    public virtual async Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(
        IReadOnlyCollection<string> sources, string? other, CancellationToken ct = default)
    {
        var result = new Dictionary<string, string?>(sources.Count, StringComparer.Ordinal);
        foreach (var source in sources)
        {
            if (result.ContainsKey(source))
            {
                continue;
            }
            var text = await TranslateAsync(source, other, ct);
            if (!string.IsNullOrEmpty(text))
            {
                result[source] = text;
            }
        }
        return result;
    }
}
