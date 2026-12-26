using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 库级 rank feature：<c>final = fused + 10·tagScore + pagerank</c>；<c>pagerank</c> 简化为「块重要度」
/// （首页块 / 标题块 / QA 块固定加分），不引入图迭代。
/// <b>标签相似度</b>：文档侧取 schema 中声明 <c>important</c> 的字段值，查询侧取问题中出现的标签值，
/// 按余弦口径 <c>|交集| / sqrt(|文档标签|·|查询标签|)</c> 计算；无命中为 0。
/// <b>块重要度</b>：按配置固定加分，用于融合分接近时把更可信的位置排前；纯查询期计算，不依赖索引产物。
/// </summary>
public static class RankFeature
{
    /// <summary>
    /// 计算每个文档的标签相似度：<paramref name="importantFieldsByKnowledge"/> 只应包含启用 rank feature
    /// 且声明了 <c>important</c> 字段的知识库。
    /// </summary>
    public static IReadOnlyDictionary<long, double> ComputeTagScores(string question,
        IReadOnlyDictionary<long, IReadOnlyList<AiMetadataField>> importantFieldsByKnowledge,
        IReadOnlyList<AiKnowledgeDocumentMetaRow> metadataRows)
    {
        var result = new Dictionary<long, double>();
        if (string.IsNullOrWhiteSpace(question) || importantFieldsByKnowledge.Count == 0 || metadataRows.Count == 0)
        {
            return result;
        }

        var docTagsById = new Dictionary<long, HashSet<string>>();
        var queryTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in metadataRows)
        {
            if (!importantFieldsByKnowledge.TryGetValue(row.KnowledgeId, out var fields) || fields.Count == 0)
            {
                continue;
            }
            var values = ExtractValues(row.MetaFieldsJson, fields.Select(field => field.Key).ToHashSet(StringComparer.OrdinalIgnoreCase));
            if (values.Count == 0)
            {
                continue;
            }
            var docTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in values)
            {
                docTags.Add(value);
                if (question.Contains(value, StringComparison.OrdinalIgnoreCase))
                {
                    queryTags.Add(value);
                }
            }
            docTagsById[row.DocumentId] = docTags;
        }

        if (queryTags.Count == 0)
        {
            return result;
        }
        foreach (var (documentId, docTags) in docTagsById)
        {
            var intersection = docTags.Count(queryTags.Contains);
            if (intersection > 0)
            {
                result[documentId] = intersection / Math.Sqrt((double)docTags.Count * queryTags.Count);
            }
        }
        return result;
    }

    /// <summary>
    /// 按「融合分 + 标签 + tsim + 块重要度」重排候选；分数相同保持原顺序。
    /// <paramref name="keywordTsim"/> 为关键词通道 IDF 相似度（唯一来自 IAiKeywordScorer），
    /// 与标签分、块重要度共用同一条加性链，不新建第二套提权来源。
    /// </summary>
    public static IReadOnlyList<(AiKnowledgeCitationRow Row, double Score)> Boost(
        IReadOnlyList<(AiKnowledgeCitationRow Row, double Score)> candidates,
        IReadOnlyDictionary<long, double> tagScoreByDocument, AiRagRankFeatureOptions options,
        IReadOnlyDictionary<long, double>? keywordTsim = null)
    {
        var tsimWeight = Math.Max(0d, options.TsimWeight);
        return candidates
            .Select((candidate, index) => (candidate.Row,
                Score: candidate.Score
                       + options.TagWeight * tagScoreByDocument.GetValueOrDefault(candidate.Row.DocumentId)
                       + tsimWeight * (keywordTsim?.GetValueOrDefault(candidate.Row.ChunkId) ?? 0d)
                       + BlockImportance(candidate.Row, options),
                OriginalIndex: index))
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.OriginalIndex)
            .Select(item => (item.Row, item.Score))
            .ToArray();
    }

    private static double BlockImportance(AiKnowledgeCitationRow row, AiRagRankFeatureOptions options)
        => (row.Page == 1 ? options.FirstPageWeight : 0d)
           + (!string.IsNullOrWhiteSpace(row.Heading) ? options.HeadingWeight : 0d)
           + (!string.IsNullOrWhiteSpace(row.Questions) ? options.QuestionBlockWeight : 0d);

    /// <summary>从元数据 JSON 中提取指定键的字符串值；数组按项展开，非法 JSON 按空处理。</summary>
    private static List<string> ExtractValues(string? json, HashSet<string> keys)
    {
        var values = new List<string>();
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
                if (!keys.Contains(property.Name))
                {
                    continue;
                }
                switch (property.Value.ValueKind)
                {
                    case JsonValueKind.String:
                        AddValue(values, property.Value.GetString());
                        break;
                    case JsonValueKind.Array:
                        foreach (var item in property.Value.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String)
                            {
                                AddValue(values, item.GetString());
                            }
                        }
                        break;
                }
            }
        }
        catch (JsonException)
        {
            // 元数据是索引期抽取值，损坏时按无标签处理，不阻断检索。
        }
        return values;
    }

    private static void AddValue(List<string> values, string? value)
    {
        var trimmed = value?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            values.Add(trimmed);
        }
    }
}
