using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Infrastructure.Serialization.Translation;
using RuoYi.Infrastructure.Serialization.Translation.Providers;
using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Persistence;

/// <summary>
/// 流程分类 id → 名称翻译（对应源 <c>CategoryNameTranslationImpl</c>，类型键 category_id_to_name）：
/// 复用共享内核的 ID 批量翻译基类（一次取数 + 逗号分隔多值 + 批量缓存），模块自行注册，不改共享内核。
/// </summary>
public sealed class FlowCategoryNameTranslationProvider(
    IFreeSql fsql,
    ICacheStore cache,
    IOptions<TranslationCacheOptions> options,
    ILogger<FlowCategoryNameTranslationProvider> logger)
    : IdLookupTranslationProvider(cache, options, logger)
{
    /// <inheritdoc />
    public override string TypeKey => WorkflowConstants.CATEGORY_ID_TO_NAME;

    /// <inheritdoc />
    protected override async Task<IReadOnlyDictionary<long, string?>> LoadAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct)
    {
        var idArray = ids as long[] ?? [.. ids];
        var rows = await fsql.Select<FlowCategory>()
            .Where(a => idArray.Contains(a.CategoryId))
            .ToListAsync(a => new KeyValuePair<long, string?>(a.CategoryId, a.CategoryName), ct);
        return rows.ToDictionary(row => row.Key, row => row.Value);
    }
}
