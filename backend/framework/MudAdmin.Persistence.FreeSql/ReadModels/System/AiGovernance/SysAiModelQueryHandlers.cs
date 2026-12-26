using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>AI 模型分页 Handler（docs/需求说明-05-AI.md；默认项优先、主键升序）。</summary>
public sealed class GetSysAiModelPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiModelPageQuery, PageResult<SysAiModelVo>>
{
    public async ValueTask<PageResult<SysAiModelVo>> Handle(GetSysAiModelPageQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Query;
        var select = fsql.Select<SysAiModel>()
            .WhereIf(!string.IsNullOrEmpty(filter.ModelKey), a => a.ModelKey.Contains(filter.ModelKey!))
            .WhereIf(!string.IsNullOrEmpty(filter.DisplayName), a => a.DisplayName.Contains(filter.DisplayName!))
            .WhereIf(!string.IsNullOrEmpty(filter.ModelType), a => a.ModelType == filter.ModelType)
            .WhereIf(!string.IsNullOrEmpty(filter.Status), a => a.Status == filter.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.ModelKey.Contains(query.Keyword!) ||
                a.DisplayName.Contains(query.Keyword!) ||
                a.ModelName!.Contains(query.Keyword!) ||
                a.Provider!.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        var entities = await select
            .OrderByDescending(a => a.IsDefault)
            .OrderBy(a => a.Id)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(cancellationToken);

        return PageResult.Build(entities.Select(SysAiModelMapper.ToVo).ToList(), total);
    }
}

/// <summary>AI 模型详情 Handler（密钥只回掩码）。</summary>
public sealed class GetSysAiModelQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiModelQuery, SysAiModelVo?>
{
    public async ValueTask<SysAiModelVo?> Handle(GetSysAiModelQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysAiModel>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        return entity is null ? null : SysAiModelMapper.ToVo(entity);
    }
}

/// <summary>
/// 模型模板预设目录 Handler：按用途过滤、Sort 升序；
/// 与前端静态预设相比，此处是「从模板快速填充」的唯一事实来源。
/// </summary>
public sealed class GetAiProviderModelPresetsQueryHandler(ISysAiProviderModelPresetRepository repository)
    : IQueryHandler<GetAiProviderModelPresetsQuery, IReadOnlyList<AiProviderModelPresetVo>>
{
    public async ValueTask<IReadOnlyList<AiProviderModelPresetVo>> Handle(GetAiProviderModelPresetsQuery query,
        CancellationToken cancellationToken)
    {
        var items = await repository.ListEnabledAsync(cancellationToken);
        var modelType = string.IsNullOrWhiteSpace(query.ModelType) ? null : query.ModelType.Trim();
        return items
            .Where(item => modelType is null
                || string.Equals(item.ModelType, modelType, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Sort)
            .ThenBy(item => item.Provider)
            .ThenBy(item => item.ModelName)
            .Select(item => new AiProviderModelPresetVo(item.Provider, item.ModelType, item.ModelName,
                item.Dimension, item.SupportsTools, item.BaseUrl, item.DocsUrl, item.Sort))
            .ToList();
    }
}

/// <summary>实体 → 视图（唯一映射点，避免多个 Handler 各写一份掩码口径）。</summary>
internal static class SysAiModelMapper
{
    public static SysAiModelVo ToVo(SysAiModel entity) => new()
    {
        Id = entity.Id,
        ModelKey = entity.ModelKey,
        ModelType = entity.ModelType,
        DisplayName = entity.DisplayName,
        Provider = entity.Provider,
        BaseUrl = entity.BaseUrl,
        ApiKeyMasked = Mask(entity.ApiKey),
        HasApiKey = !string.IsNullOrEmpty(entity.ApiKey),
        ModelName = entity.ModelName,
        TimeoutSeconds = entity.TimeoutSeconds,
        MaxContextMessages = entity.MaxContextMessages,
        ContextWindowTokens = entity.ContextWindowTokens,
        SystemPrompt = entity.SystemPrompt,
        SupportsTools = entity.SupportsTools,
        SupportsVision = entity.SupportsVision,
        SupportsStructuredOutput = entity.SupportsStructuredOutput,
        SupportsReasoning = entity.SupportsReasoning,
        Temperature = entity.Temperature,
        TopP = entity.TopP,
        MaxOutputTokens = entity.MaxOutputTokens,
        Dimension = entity.Dimension,
        TokenizerAssetId = entity.TokenizerAssetId,
        MaxTokens = entity.MaxTokens,
        BatchSize = entity.BatchSize,
        ReasoningEffort = entity.ReasoningEffort,
        ReasoningOutput = entity.ReasoningOutput,
        Status = entity.Status,
        IsDefault = entity.IsDefault,
        FallbackChain = entity.GetFallbackChain(),
        DailyCallLimit = entity.DailyCallLimit,
        DailyTokenLimit = entity.DailyTokenLimit,
        Remark = entity.Remark,
        CreateTime = entity.CreateTime,
        UpdateTime = entity.UpdateTime
    };

    /// <summary>掩码：保留前 3 位与后 4 位（长度不足时全掩），任何情况下不回明文</summary>
    private static string? Mask(string? apiKey)
    {
        if (string.IsNullOrEmpty(apiKey))
        {
            return null;
        }
        return apiKey.Length <= 8 ? "****" : apiKey[..3] + "****" + apiKey[^4..];
    }
}
