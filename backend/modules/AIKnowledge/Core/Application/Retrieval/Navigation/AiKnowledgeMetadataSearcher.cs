using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Navigation;

/// <summary>
/// 元数据精筛：按库声明的 schema 校验条件键，只收窄不放宽；未声明键或无条件视为未应用。
/// 返回命中文档与其元数据键值，作为 read_chunk / list_documents 的定位入口。
/// </summary>
public sealed class AiKnowledgeMetadataSearcher(
    IAiKnowledgeProbeStore probeStore,
    IAiKnowledgeRetrievalReadStore readStore,
    IAiKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard) : IAiKnowledgeMetadataSearcher
{
    /// <summary>单次返回文档条数上限。</summary>
    private const int MaxDocuments = 200;

    public async Task<AiKnowledgeMetadataSearchResult> SearchAsync(AiKnowledgeMetadataSearchQuery query,
        CancellationToken ct = default)
    {
        if (query.KnowledgeId <= 0)
        {
            return new AiKnowledgeMetadataSearchResult(false, "知识库无效", []);
        }
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.ReadBit, ct);

        var knowledge = await knowledgeStore.GetAsync(query.KnowledgeId, ct);
        var fields = AiKnowledgeMetadataSchema.Parse(knowledge?.MetadataSchemaJson);
        var allowedKeys = fields.Select(field => field.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (allowedKeys.Count == 0)
        {
            return new AiKnowledgeMetadataSearchResult(false, "该知识库未声明元数据字段，无法精筛", []);
        }

        var rows = await readStore.ListDocumentMetadataAsync([query.KnowledgeId], null, ct);
        var evaluated = MetadataFilterEvaluator.Evaluate(rows, query.Filter, allowedKeys);
        if (!evaluated.Applied)
        {
            return new AiKnowledgeMetadataSearchResult(false,
                "条件键与库声明字段无交集，未执行精筛（避免伪造命中）", []);
        }

        var limit = Math.Clamp(query.Limit, 1, MaxDocuments);
        var documentIds = evaluated.DocumentIds.Take(limit).ToList();
        var summaries = await probeStore.ListDocumentSummariesAsync([query.KnowledgeId], documentIds, ct);
        var summaryById = summaries.ToDictionary(row => row.DocumentId);
        var matchedRows = rows.Where(row => documentIds.Contains(row.DocumentId)).ToList();
        var documents = new List<AiKnowledgeMetadataSearchHit>(matchedRows.Count);
        foreach (var row in matchedRows)
        {
            summaryById.TryGetValue(row.DocumentId, out var summary);
            documents.Add(new AiKnowledgeMetadataSearchHit(row.DocumentId,
                summary?.FileName ?? "", summary?.DocumentCode,
                ParseMetaFields(row.MetaFieldsJson)));
        }

        documents.Sort((left, right) => left.DocumentId.CompareTo(right.DocumentId));
        AiKnowledgeMetrics.OnNavigateCall(AiRetrievalToolNames.SearchMetadata, "ok");
        var message = evaluated.DocumentIds.Count > documents.Count
            ? $"命中文档较多，仅返回前 {documents.Count} 条"
            : null;
        return new AiKnowledgeMetadataSearchResult(true, message, documents);
    }

    /// <summary>解析元数据 JSON 对象为展示用字典；数组以逗号连接，非法内容返回空字典。</summary>
    private static IReadOnlyDictionary<string, string> ParseMetaFields(string? json)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json))
        {
            return values;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return values;
            }
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var parts = new List<string>();
                switch (property.Value.ValueKind)
                {
                    case JsonValueKind.String:
                        Add(parts, property.Value.GetString());
                        break;
                    case JsonValueKind.Number:
                    case JsonValueKind.True:
                    case JsonValueKind.False:
                        parts.Add(property.Value.GetRawText());
                        break;
                    case JsonValueKind.Array:
                        foreach (var item in property.Value.EnumerateArray())
                        {
                            switch (item.ValueKind)
                            {
                                case JsonValueKind.String:
                                    Add(parts, item.GetString());
                                    break;
                                case JsonValueKind.Number:
                                case JsonValueKind.True:
                                case JsonValueKind.False:
                                    parts.Add(item.GetRawText());
                                    break;
                            }
                        }
                        break;
                }
                if (parts.Count > 0)
                {
                    values[property.Name] = string.Join(',', parts);
                }
            }
        }
        catch (JsonException)
        {
            // 抽取失败的文档保留主键定位能力，键值留空即可。
        }
        return values;
    }

    private static void Add(List<string> values, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            values.Add(value.Trim());
        }
    }
}
