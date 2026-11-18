using RuoYi.Api.Contracts.Dictionaries;
using RuoYi.Api.Contracts.Translation;
using RuoYi.SharedKernel.Attributes;

namespace RuoYi.Infrastructure.Serialization.Translation.Providers;

/// <summary>
/// 字典值 → 字典标签（other = 字典类型）：
/// 复用 <see cref="IDictService"/> 的 Redis 缓存与字典 CRUD 的失效语义（不再另建一份内存缓存），
/// 支持逗号分隔多值（"0,1" → "正常,停用"）。未命中返回 null，由回填器保持字段为空。
/// </summary>
public sealed class DictTranslationProvider(IDictService dictService) : TranslationProviderBase
{
    /// <inheritdoc />
    public override string TypeKey => TranslationType.DICT_LABEL.ToKey();

    /// <inheritdoc />
    public override async Task<string?> TranslateAsync(string source, string? other, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(other))
        {
            return null;
        }

        var label = await dictService.GetDictLabelAsync(other, source, TranslationIds.Separator.ToString(), ct);
        return string.IsNullOrEmpty(label) ? null : label;
    }
}
