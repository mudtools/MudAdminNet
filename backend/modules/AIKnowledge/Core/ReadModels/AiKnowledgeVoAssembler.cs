using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Options;


namespace MudAdmin.Modules.AiKnowledge.ReadModels;

/// <summary>
/// 知识库行 → VO 装配：批量加载模型、文档计数、引用摘要、能力位与所有者/部门名称，
/// 列表页与详情共用同一入口，避免逐行查询与两处映射漂移。
/// </summary>
public sealed class AiKnowledgeVoAssembler(
    IFreeSql fsql,
    IAiModelCatalog modelCatalog,
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    IAiKnowledgeChunkPipelineStore pipelineStore,
    ISystemDirectory directory,
    IOptions<AiRagOptions> ragOptions)
{
    /// <summary>
    /// 图谱/本体有效开关：库级显式值优先，未设置（null）时回落全局默认。
    /// 读模型必须给前端有效值，避免"全局已开、列表显示关"的误导。
    /// </summary>
    private bool EffectiveGraphEnabled(AiKnowledgeBase row)
        => row.GraphEnabled ?? ragOptions.Value.Compile.GraphEnabled;

    private bool EffectiveOntologyEnabled(AiKnowledgeBase row)
        => row.OntologyEnabled ?? ragOptions.Value.Compile.OntologyEnabled;

    public async Task<List<AiKnowledgeVo>> AssembleAsync(IReadOnlyList<AiKnowledgeBase> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }
        var ids = rows.Select(a => a.Id).ToArray();
        var documents = await fsql.Select<AiKnowledgeDocument>().Where(a => ids.Contains(a.KnowledgeId))
            .ToListAsync(a => new { a.KnowledgeId, a.Status, a.VectorSyncStatus }, cancellationToken);
        var models = await modelCatalog.ListAsync(rows.Select(a => a.EmbeddingModelKey).Distinct().ToArray(),
            cancellationToken);
        var modelMap = models.ToDictionary(a => a.ModelKey);
        var summaries = await knowledgeStore.GetReferenceSummariesAsync(ids, cancellationToken);
        var capabilities = await accessGuard.GetCapabilitiesAsync(ids, cancellationToken);
        var ownerIds = rows.Select(a => a.OwnerId).Where(a => a > 0).Distinct().ToArray();
        var ownerNames = ownerIds.Length == 0
            ? new Dictionary<long, string>()
            : await directory.GetUserNamesAsync(ownerIds, cancellationToken);
        var ownerDeptIds = (await Task.WhenAll(ownerIds.Select(async id => (Id: id,
                DeptId: await directory.GetUserDeptIdAsync(id, cancellationToken)))))
            .Where(a => a.DeptId is > 0)
            .ToDictionary(a => a.Id, a => a.DeptId!.Value);
        var deptNames = ownerDeptIds.Count == 0
            ? new Dictionary<long, string>()
            : await directory.GetDeptNamesAsync(ownerDeptIds.Values.Distinct().ToArray(), cancellationToken);
        // 生效管线按库聚合：未绑定的库不在结果中，避免逐行查询。
        var activePipelines = (await pipelineStore.ListActiveAsync(ids, cancellationToken))
            .GroupBy(a => a.KnowledgeId)
            .ToDictionary(g => g.Key, g => g.First());
        return rows.Select(row =>
        {
            modelMap.TryGetValue(row.EmbeddingModelKey, out var model);
            // 计数口径唯一来源：与工作台、业务端详情共用（见 AiKnowledgeDocumentCounts）。
            var counts = AiKnowledgeDocumentCounts.FromRows(documents
                .Where(a => a.KnowledgeId == row.Id)
                .Select(a => (a.Status, (string?)a.VectorSyncStatus)));
            summaries.TryGetValue(row.Id, out var references);
            capabilities.TryGetValue(row.Id, out var capability);
            ownerNames.TryGetValue(row.OwnerId, out var ownerName);
            deptNames.TryGetValue(ownerDeptIds.GetValueOrDefault(row.OwnerId), out var deptName);
            activePipelines.TryGetValue(row.Id, out var activePipeline);
            return new AiKnowledgeVo
            {
                Id = row.Id,
                Code = row.Code,
                Name = row.Name,
                Description = row.Description,
                EmbeddingModelKey = row.EmbeddingModelKey,
                EmbeddingModelName = model?.DisplayName ?? "模型不存在",
                EmbeddingDimension = model?.Dimension ?? 0,
                RerankModelKey = row.RerankModelKey,
                Status = row.Status,
                OwnerId = row.OwnerId,
                OwnerName = ownerName ?? "",
                DeptName = deptName ?? "",
                DocumentCount = counts.Total,
                ReadyDocumentCount = counts.Ready,
                FailedDocumentCount = counts.Failed,
                SyncingDocumentCount = counts.Syncing,
                DraftReferenceCount = references?.DraftCount ?? 0,
                PublishedReferenceCount = references?.PublishedCount ?? 0,
                ArchivedReferenceCount = references?.ArchivedCount ?? 0,
                DraftReferences = references?.DraftReferences ?? [],
                PublishedReferences = references?.PublishedReferences ?? [],
                ArchivedReferences = references?.ArchivedReferences ?? [],
                CanQuery = capability?.CanQuery ?? false,
                CanRead = capability?.CanRead ?? false,
                CanEditDocuments = capability?.CanEditDocuments ?? false,
                CanManage = capability?.CanManage ?? false,
                ChunkTargetChars = row.ChunkTargetChars,
                ChunkOverlapChars = row.ChunkOverlapChars,
                MetadataSchemaJson = row.MetadataSchemaJson,
                ChunkingPreset = row.ChunkingPreset,
                ChunkingEffectiveSource = AiKnowledgeChunkingPresets.DescribeEffectiveSource(
                    row.ChunkingPreset, ragOptions.Value.ChunkingStrategy),
                ChunkOverlapPercent = row.ChunkOverlapPercent,
                AutoQuestions = row.AutoQuestions,
                DefaultOcrMode = row.DefaultOcrMode,
                VisualModelKey = row.VisualModelKey,
                ParentChild = row.ParentChild,
                VectorSimilarityWeight = row.VectorSimilarityWeight,
                VectorOnly = row.VectorOnly,
                RankFeatureEnabled = row.RankFeatureEnabled,
                TableRowsPerChunk = row.TableRowsPerChunk,
                QueryExpansionEnabled = row.QueryExpansionEnabled,
                QueryExpansionModelKey = row.QueryExpansionModelKey,
                ClaimFilterEnabled = row.ClaimFilterEnabled,
                GraphEnabled = EffectiveGraphEnabled(row),
                OntologyEnabled = EffectiveOntologyEnabled(row),
                ActivePipelineVersionId = activePipeline?.Id,
                ActivePipelineName = activePipeline?.Name,
                ActivePipelineKind = activePipeline?.Kind ?? "",
                ActivePipelineHash = activePipeline?.PipelineHash ?? "",
                Version = row.Version,
                CreateTime = row.CreateTime,
                UpdateTime = row.UpdateTime
            };
        }).ToList();
    }
}
