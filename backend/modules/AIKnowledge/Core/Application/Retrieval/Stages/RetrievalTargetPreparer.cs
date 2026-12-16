using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

public sealed partial class RetrievalTargetPreparer(
    IAiKnowledgeRepository repository,
    IAiKnowledgeCatalog knowledgeCatalog,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions,
    ILogger<RetrievalTargetPreparer> logger)
{
    public async Task<RetrievalPlan?> PrepareAsync(AiKnowledgeRetrievalRequest request, IRetrievalTraceSink trace,
        CancellationToken ct)
    {
        var knowledgeIds = request.KnowledgeIds.Distinct().ToArray();
        if (knowledgeIds.Length == 0 || string.IsNullOrWhiteSpace(request.Question))
        {
            return null;
        }
        if (!double.IsFinite(request.Config.Threshold) || request.Config.Threshold is < 0 or > 1)
        {
            throw new ServiceException("知识检索阈值配置无效");
        }
        var visibleKnowledgeIds = await (await accessGuard.ApplyVisibilityAsync(
                AiKnowledgeResourceAccess.ReadBit, ct))
            .Where(a => knowledgeIds.Contains(a.Id))
            .ToListAsync(a => a.Id, ct);
        if (visibleKnowledgeIds.Count == 0)
        {
            return null;
        }
        var rag = ragOptions.Value;
        var retrievalSettings = (await repository.ListRetrievalSettingsAsync(visibleKnowledgeIds, ct))
            .ToDictionary(a => a.KnowledgeId);
        var weightByKnowledge = visibleKnowledgeIds.ToDictionary(
            id => id,
            id =>
            {
                var setting = retrievalSettings.GetValueOrDefault(id);
                if (setting?.VectorOnly == true)
                {
                    return 1d;
                }
                return Math.Clamp(setting?.VectorSimilarityWeight ?? rag.VectorSimilarityWeight,
                    0d, 1d);
            });
        var keywordKnowledgeIds = visibleKnowledgeIds
            .Where(id => retrievalSettings.GetValueOrDefault(id)?.VectorOnly != true)
            .ToArray();
        var health = await knowledgeCatalog.GetHealthAsync(visibleKnowledgeIds, ct);
        var unavailable = health.Where(item => !item.Exists || !item.Enabled).ToArray();
        if (unavailable.Length > 0)
        {
            throw new ServiceException($"知识库不可用：{string.Join("、", unavailable.Select(item => item.Name))}");
        }
        var topK = Math.Clamp(request.Config.TopK, 1, AiRagOptions.MaxRetrievalCandidates);
        if (request.Config.TopK > topK)
        {
            Log.RetrievalCandidateCap(logger, "TopK", request.Config.TopK, topK);
        }
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(rag.RetrievalTimeoutSeconds, 1, 120)));
        try
        {
            var targets = await repository.ListRetrievalTargetsAsync(visibleKnowledgeIds, timeout.Token);
            if (targets.Count == 0)
            {
                timeout.Dispose();
                return null;
            }
            IReadOnlyCollection<long>? allowedDocumentIds = null;
            if (request.MetadataFilter is { Conditions.Count: > 0 })
            {
                AiMetadataFilterValidator.ValidateOrThrow(request.MetadataFilter,
                    visibleKnowledgeIds
                        .Select(id => retrievalSettings.GetValueOrDefault(id)?.MetadataSchemaJson)
                        .Where(json => !string.IsNullOrWhiteSpace(json))
                        .ToArray());
                if (!rag.MetadataFilterEnabled)
                {
                    trace.AddStage("metadata_filter", targets.Count, 0, "元数据过滤总开关已关闭");
                    timeout.Dispose();
                    return null;
                }
                var metadataRows = await repository.ListDocumentMetadataAsync(visibleKnowledgeIds, null,
                    timeout.Token);
                var filterResult = MetadataFilterEvaluator.Evaluate(metadataRows, request.MetadataFilter,
                    request.MetadataKeys);
                if (filterResult.Applied)
                {
                    trace.AddStage("metadata_filter", targets.Count, filterResult.DocumentIds.Count);
                    if (filterResult.DocumentIds.Count == 0)
                    {
                        timeout.Dispose();
                        return null;
                    }
                    var allowed = filterResult.DocumentIds.ToHashSet();
                    targets = targets.Where(target => allowed.Contains(target.DocumentId)).ToArray();
                    allowedDocumentIds = allowed;
                    if (targets.Count == 0)
                    {
                        timeout.Dispose();
                        return null;
                    }
                }
            }
            return new RetrievalPlan
            {
                Request = request,
                Rag = rag,
                VisibleKnowledgeIds = visibleKnowledgeIds,
                RetrievalSettings = retrievalSettings,
                WeightByKnowledge = weightByKnowledge,
                KeywordKnowledgeIds = keywordKnowledgeIds,
                Targets = targets,
                AllowedDocumentIds = allowedDocumentIds,
                TopK = topK,
                TimeoutSource = timeout,
            };
        }
        catch
        {
            timeout.Dispose();
            throw;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "检索参数 {Parameter} 请求值 {Requested} 超出系统上限，已按 {Actual} 执行（BUG-03：不再静默截断）")]
        public static partial void RetrievalCandidateCap(ILogger logger, string parameter, int requested, int actual);
    }
}
