using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Platform.Serialization.Translation.Providers;

/// <summary>
/// 字典值 → 字典标签（other = 字典类型）：
/// 复用 <see cref="IDictService"/> 的 Redis 缓存与字典 CRUD 的失效语义（不再另建一份内存缓存），
/// 批量翻译一次取整份字典后在内存建映射（消除逐值 Redis GET + 反序列化），
/// 支持逗号分隔多值（"0,1" → "正常,停用"）。未命中返回 null，由回填器保持字段为空。
/// 多值语义与 ID 型翻译一致：未命中片段直接跳过，不产生悬挂分隔符（"0,9" → "正常"）。
/// </summary>
public sealed class DictTranslationProvider(IDictService dictService) : TranslationProviderBase
{
    private static readonly IReadOnlyDictionary<string, string?> Empty =
        new Dictionary<string, string?>();

    /// <inheritdoc />
    public override string TypeKey => TranslationType.DictLabel.ToKey();

    /// <inheritdoc />
    public override async Task<string?> TranslateAsync(string source, string? other, CancellationToken ct = default)
        => (await TranslateBatchAsync([source], other, ct)).GetValueOrDefault(source);

    /// <inheritdoc />
    public override async Task<IReadOnlyDictionary<string, string?>> TranslateBatchAsync(
        IReadOnlyCollection<string> sources, string? other, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(other) || sources.Count == 0)
        {
            return Empty;
        }

        // 一次取字典列表（Redis 命中即回，未命中回查数据库），后续纯内存映射
        var datas = await dictService.GetDictDataByTypeAsync(other, ct);
        if (datas.Count == 0)
        {
            return Empty;
        }

        // 索引器覆盖而非 ToDictionary：同一 DictValue 重复时后者胜出，不抛异常
        var map = new Dictionary<string, string>(datas.Count, StringComparer.Ordinal);
        foreach (var data in datas)
        {
            map[data.DictValue ?? string.Empty] = data.DictLabel ?? string.Empty;
        }

        var result = new Dictionary<string, string?>(sources.Count, StringComparer.Ordinal);
        foreach (var source in sources)
        {
            var text = source.Contains(TranslationIds.Separator)
                ? string.Join(TranslationIds.Separator, source.Split(TranslationIds.Separator)
                    .Select(value => map.GetValueOrDefault(value, string.Empty))
                    .Where(label => label.Length > 0))
                : map.GetValueOrDefault(source, string.Empty);
            if (!string.IsNullOrEmpty(text))
            {
                result[source] = text;
            }
        }
        return result;
    }
}
