using Microsoft.Extensions.AI;

using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Tools.Sources;

/// <summary>
/// 元数据筛选工具（search_metadata）：按库声明字段结构化过滤文档，只收窄可见范围不放宽权限。
/// </summary>
internal sealed class SearchMetadataRetrievalTool(
    IEnumerable<IAiKnowledgeMetadataSearcher> metadataSearchers,
    IAiContentMasker contentMasker) : IAiRetrievalTool
{
    private readonly IAiKnowledgeMetadataSearcher? _metadataSearcher = metadataSearchers.FirstOrDefault();

    public string ToolName => AiToolCatalog.SearchMetadataToolName;

    public AIFunction CreateFunction(AiRetrievalToolContext context, string description)
        => RetrievalToolSupport.CreateFromCarrier(new Carrier(this, context), nameof(Carrier.Invoke), ToolName,
            description);

    public AIFunction CreatePlaceholder(string description)
        => RetrievalToolSupport.Placeholder(ToolName, description);

    /// <summary>执行一次元数据筛选并下发命中文档及其命中的元数据键值。</summary>
    public async Task<string> SearchMetadataAsync(AiMetadataFilterCall call, CancellationToken ct)
    {
        var scope = call.Scope;
        var toolName = AiToolCatalog.SearchMetadataToolName;
        if (_metadataSearcher is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(toolName, "error");
            return Error("error", "知识元数据筛选服务当前不可用，请稍后重试");
        }

        var (effectiveKnowledgeId, reject) = RetrievalToolSupport.ResolveBoundKnowledge(call.KnowledgeId,
            call.KnowledgeIds);
        if (reject is not null || effectiveKnowledgeId is null)
        {
            AiKnowledgeMetrics.OnNavigateCall(toolName, "forbidden");
            return reject!;
        }

        if (RetrievalToolSupport.CheckBudget(scope, call.Budget) is { } budgetReject)
        {
            AiKnowledgeMetrics.OnNavigateCall(toolName, "blocked");
            return budgetReject;
        }

        var normalizedLogic = string.Equals(call.Logic, "or", StringComparison.OrdinalIgnoreCase) ? "or" : "and";
        var filter = new AiMetadataFilter(call.Conditions ?? [], normalizedLogic);
        var (intentValue, intentError) = RetrievalToolSupport.ResolveIntent(call.Intent, required: false,
            fallback: string.Join(" ", filter.Conditions.Select(item => item.Key)));
        if (intentError is not null)
        {
            return intentError;
        }

        var effectiveLimit = Math.Clamp(call.Limit ?? RetrievalToolSupport.DefaultMetadataLimit, 1,
            RetrievalToolSupport.MaxGrepLimit);
        var serializedConditions = filter.Conditions.Select(item => $"{item.Key}{item.Op}{item.Value ?? ""}");
        var callKey = $"search_metadata|{intentValue}|{effectiveKnowledgeId.Value}|{normalizedLogic}"
            + $"{effectiveLimit}|" + string.Join("|", serializedConditions);
        if (!scope.Retrieval.TryBeginSameCall(callKey, call.Budget.MaxSameCall))
        {
            AiKnowledgeMetrics.OnNavigateCall(toolName, "blocked");
            return BlockedEnvelope("retrieval_repeat_blocked", "同一元数据筛选参数每轮调用已达上限。");
        }

        scope.Retrieval.MarkSearchStarted();
        var result = await _metadataSearcher.SearchAsync(new AiKnowledgeMetadataSearchQuery(scope.UserId,
            effectiveKnowledgeId.Value, filter, effectiveLimit), ct);
        var documents = new List<object>(result.Documents.Count);
        foreach (var document in result.Documents)
        {
            documents.Add(new
            {
                documentId = RetrievalToolSupport.IdString(document.DocumentId),
                fileName = await MaskAsync(document.FileName, ct),
                documentCode = document.DocumentCode,
                metaFields = document.MetaFields
            });
        }

        AiKnowledgeMetrics.OnNavigateCall(toolName, "ok");
        return Serialize(new
        {
            status = "ok",
            knowledgeId = RetrievalToolSupport.IdString(effectiveKnowledgeId.Value),
            applied = result.Applied,
            message = result.Message,
            documents,
            hint = RetrievalToolSupport.HintPrefix
        });
    }

    private Task<string> MaskAsync(string? value, CancellationToken ct)
        => RetrievalToolSupport.MaskAsync(contentMasker, value, ct);

    private static string BlockedEnvelope(string status, string message)
        => RetrievalToolSupport.BlockedEnvelope(status, message);

    private static string Error(string status, string message) => RetrievalToolSupport.Error(status, message);

    private static string Serialize(object value) => RetrievalToolSupport.Serialize(value);

    private sealed class Carrier(SearchMetadataRetrievalTool owner, AiRetrievalToolContext context)
    {
        public async Task<string> Invoke(string? knowledgeId = null,
            IReadOnlyList<AiMetadataFilterCondition>? conditions = null, string? logic = null, int? limit = null,
            string? intent = null, CancellationToken ct = default)
        {
            var call = new AiMetadataFilterCall(context.Scope, context.AgentId, context.AgentVersionId,
                context.KnowledgeIds, context.Config, context.Budget, knowledgeId, conditions, logic, limit,
                intent);
            return await owner.SearchMetadataAsync(call, ct).ConfigureAwait(false);
        }
    }
}
