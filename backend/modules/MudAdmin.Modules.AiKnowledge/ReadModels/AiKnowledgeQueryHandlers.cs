using FreeSql;
using Mediator;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Options;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.ReadModels;

public sealed class GetAiKnowledgePageQueryHandler(
    IFreeSql fsql,
    IAiModelCatalog modelCatalog,
    IAiAgentKnowledgeStore knowledgeStore,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetAiKnowledgePageQuery, PageResult<AiKnowledgeVo>>
{
    private const string PermissionKey = "ai:knowledge:list";

    public async ValueTask<PageResult<AiKnowledgeVo>> Handle(GetAiKnowledgePageQuery query,
        CancellationToken cancellationToken)
    {
        var select = fsql.Select<AiKnowledgeEntity>()
            .WhereIf(!string.IsNullOrWhiteSpace(query.Name), a => a.Name.Contains(query.Name!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.Name.Contains(query.Keyword!) || a.Description!.Contains(query.Keyword!));
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.CreateDept, a => a.OwnerId, PermissionKey, cancellationToken);
        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        foreach (var order in OrderByMapper.Map<AiKnowledgeEntity>(page))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderBy(a => a.Id)
            .Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);
        return PageResult.Build(await DecorateAsync(rows, modelCatalog, knowledgeStore, fsql, cancellationToken), total);
    }

    internal static async Task<List<AiKnowledgeVo>> DecorateAsync(IReadOnlyList<AiKnowledgeEntity> rows,
        IAiModelCatalog modelCatalog, IAiAgentKnowledgeStore knowledgeStore, IFreeSql fsql,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }
        var ids = rows.Select(a => a.Id).ToArray();
        var documents = await fsql.Select<AiKnowledgeDocument>().Where(a => ids.Contains(a.KnowledgeId))
            .ToListAsync(a => new { a.KnowledgeId, a.Status }, cancellationToken);
        var models = await modelCatalog.ListAsync(rows.Select(a => a.EmbeddingModelKey).Distinct().ToArray(),
            cancellationToken);
        var modelMap = models.ToDictionary(a => a.ModelKey);
        var referenced = (await knowledgeStore.ListActiveKnowledgeIdsAsync(cancellationToken)).ToHashSet();
        return rows.Select(row =>
        {
            modelMap.TryGetValue(row.EmbeddingModelKey, out var model);
            var ownDocuments = documents.Where(a => a.KnowledgeId == row.Id).ToArray();
            return new AiKnowledgeVo
            {
                Id = row.Id,
                Name = row.Name,
                Description = row.Description,
                EmbeddingModelKey = row.EmbeddingModelKey,
                EmbeddingModelName = model?.DisplayName ?? "模型不存在",
                EmbeddingDimension = model?.Dimension ?? 0,
                Status = row.Status,
                OwnerId = row.OwnerId,
                DocumentCount = ownDocuments.Length,
                ReadyDocumentCount = ownDocuments.Count(a => a.Status == AiKnowledgeDocumentStatus.Ready),
                IsReferenced = referenced.Contains(row.Id),
                Version = row.Version,
                CreateTime = row.CreateTime,
                UpdateTime = row.UpdateTime
            };
        }).ToList();
    }
}

public sealed class GetAiKnowledgeQueryHandler(
    IFreeSql fsql,
    IAiModelCatalog modelCatalog,
    IAiAgentKnowledgeStore knowledgeStore,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetAiKnowledgeQuery, AiKnowledgeVo?>
{
    private const string PermissionKey = "ai:knowledge:list";

    public async ValueTask<AiKnowledgeVo?> Handle(GetAiKnowledgeQuery query, CancellationToken cancellationToken)
    {
        var select = await fsql.Select<AiKnowledgeEntity>().Where(a => a.Id == query.Id)
            .ApplyDataPermissionAsync(currentUser, dataScope,
                a => a.CreateDept, a => a.OwnerId, PermissionKey, cancellationToken);
        var entity = await select.FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }
        var items = await GetAiKnowledgePageQueryHandler.DecorateAsync([entity], modelCatalog, knowledgeStore,
            fsql, cancellationToken);
        return items[0];
    }
}

public sealed class GetAiKnowledgeEmbeddingModelsQueryHandler(IAiModelCatalog modelCatalog)
    : IQueryHandler<GetAiKnowledgeEmbeddingModelsQuery, IReadOnlyList<AiKnowledgeEmbeddingModelOption>>
{
    public async ValueTask<IReadOnlyList<AiKnowledgeEmbeddingModelOption>> Handle(
        GetAiKnowledgeEmbeddingModelsQuery query, CancellationToken cancellationToken)
    {
        var page = await modelCatalog.PageAsync(new PageQuery(), AiModelTypes.Embedding, cancellationToken);
        return page.Rows.Select(model => new AiKnowledgeEmbeddingModelOption(
            model.ModelKey, model.DisplayName, model.Dimension, model.Enabled)).ToArray();
    }
}

public sealed class GetAiKnowledgeDocumentsQueryHandler(
    IFreeSql fsql,
    IAiKnowledgeRepository repository)
    : IQueryHandler<GetAiKnowledgeDocumentsQuery, IReadOnlyList<AiKnowledgeDocumentVo>>
{
    public async ValueTask<IReadOnlyList<AiKnowledgeDocumentVo>> Handle(GetAiKnowledgeDocumentsQuery query,
        CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(query.KnowledgeId, cancellationToken) is null)
        {
            return [];
        }
        var rows = await fsql.Select<AiKnowledgeDocument>().Where(a => a.KnowledgeId == query.KnowledgeId)
            .OrderByDescending(a => a.CreateTime).OrderBy(a => a.Id).ToListAsync(cancellationToken);
        return rows.Select(AiKnowledgeMapping.ToDocumentVo).ToArray();
    }
}

public sealed class GetAiKnowledgeReferencesQueryHandler(
    IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentVersionDirectory versionDirectory,
    IAiKnowledgeRepository repository)
    : IQueryHandler<GetAiKnowledgeReferencesQuery, IReadOnlyList<AiAgentVersionReference>>
{
    public async ValueTask<IReadOnlyList<AiAgentVersionReference>> Handle(GetAiKnowledgeReferencesQuery query,
        CancellationToken cancellationToken)
    {
        if (await repository.GetAsync(query.KnowledgeId, cancellationToken) is null)
        {
            return [];
        }
        var versionIds = await knowledgeStore.ListVersionIdsByKnowledgeAsync(query.KnowledgeId, cancellationToken);
        if (versionIds.Count == 0)
        {
            return [];
        }
        var ids = versionIds.ToHashSet();
        var versions = await versionDirectory.ListActiveVersionsAsync(cancellationToken);
        return versions.Where(a => ids.Contains(a.AgentVersionId)).OrderBy(a => a.AgentKey)
            .ThenBy(a => a.VersionNo).ToArray();
    }
}

public sealed class GetPendingAiKnowledgeDocumentIdsQueryHandler(
    IAiKnowledgeRepository repository,
    TimeProvider timeProvider) : IQueryHandler<GetPendingAiKnowledgeDocumentIdsQuery, IReadOnlyList<long>>
{
    public async ValueTask<IReadOnlyList<long>> Handle(GetPendingAiKnowledgeDocumentIdsQuery query,
        CancellationToken cancellationToken)
        => await repository.GetPendingDocumentIdsAsync(Math.Max(1, query.BatchSize), timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);
}
