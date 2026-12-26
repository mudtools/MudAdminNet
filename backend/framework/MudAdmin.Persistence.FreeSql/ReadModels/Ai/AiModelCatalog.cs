using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

public sealed class AiModelCatalog(IFreeSql fsql) : IAiModelCatalog
{
    public async Task<AiModelCatalogItem?> FindAsync(string modelKey, CancellationToken ct = default)
    {
        var model = await fsql.Select<SysAiModel>()
            .Where(item => item.ModelKey == modelKey)
            .FirstAsync(ct);
        return model is null ? null : ToItem(model);
    }

    public async Task<IReadOnlyList<AiModelCatalogItem>> ListAsync(IReadOnlyCollection<string> modelKeys,
        CancellationToken ct = default)
    {
        var keys = modelKeys.Distinct().ToArray();
        if (keys.Length == 0)
        {
            return [];
        }
        var models = await fsql.Select<SysAiModel>().Where(item => keys.Contains(item.ModelKey)).ToListAsync(ct);
        return models.Select(ToItem).ToArray();
    }

    public async Task<AiModelCatalogItem?> GetDefaultAsync(string modelType, CancellationToken ct = default)
    {
        var model = await fsql.Select<SysAiModel>()
            .Where(item => item.ModelType == modelType
                           && item.IsDefault == SystemConstants.Yes
                           && item.Status == SystemConstants.Normal)
            .OrderByDescending(item => item.UpdateTime)
            .FirstAsync(ct);
        return model is null ? null : ToItem(model);
    }

    public async Task<PageResult<AiModelCatalogItem>> PageAsync(PageQuery query, string? modelType,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, query.PageNum ?? PageQuery.DefaultPageNum);
        var size = Math.Clamp(query.PageSize ?? 100, 1, 100);
        var select = fsql.Select<SysAiModel>().Where(model => model.Status == "0");
        if (!string.IsNullOrWhiteSpace(modelType))
        {
            select = select.Where(model => model.ModelType == modelType);
        }

        var total = await select.CountAsync(ct);
        var models = await select.OrderByDescending(model => model.UpdateTime)
            .Page(page, size)
            .ToListAsync(ct);
        return PageResult.Build(models.Select(ToItem).ToList(), total);
    }

    private static AiModelCatalogItem ToItem(SysAiModel model) => new(
        model.Id, model.ModelKey, model.DisplayName, model.ModelType, model.IsDefaultModel,
        string.Equals(model.Status, "0", StringComparison.Ordinal), model.TimeoutSeconds, model.Dimension,
        model.Temperature, model.TopP, model.MaxOutputTokens,
        SupportsVision: model.SupportsImageInput,
        SupportsTools: model.SupportsToolCalls,
        SupportsStructuredOutput: model.CanUseStructuredOutput,
        SupportsReasoning: model.CanUseReasoning,
        TokenizerAssetId: model.TokenizerAssetId,
        MaxTokens: model.MaxTokens,
        BatchSize: model.BatchSize);
}
