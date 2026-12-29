using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

public sealed record AiKnowledgeGraphSemanticMergeResult(
    List<AiKnowledgeExtractedEntity> Entities,
    List<AiKnowledgeExtractedRelation> Relations,
    int CandidatePairs,
    int MergedPairs,
    bool Degraded);

/// <summary>
/// 图谱实体语义合并协作者：在精确归一去重与关系绑定前裁决候选对，
/// 建立被合并名到保留实体的重定向并回写别名、保真描述与关系端点。
/// 模型失败或解析失败保留异名双实体（降级），绝不阻断图谱编译。
/// </summary>
public static partial class AiKnowledgeGraphSemanticMerger
{
    private const int ModelContextCharBudget = 32_000;
    private const int MaxPairsPerBatch = 50;
    private const int PairPromptOverheadChars = 32;

    private static readonly Regex NumericTokenPattern = new(
        @"\d+(?:[.,]\d+)*(?:\s*(?:%|％|℃|°C|元|万元|亿元|千克|公斤|kg|KG|g|mg|km|cm|mm|ml|mL|m|s|ms|秒|分钟|小时|天|年|月|日|人|台|件|个|次|倍))?",
        RegexOptions.Compiled);

    public static async Task<AiKnowledgeGraphSemanticMergeResult> MergeAsync(
        IReadOnlyList<AiKnowledgeExtractedEntity> entities,
        IReadOnlyList<AiKnowledgeExtractedRelation> relations,
        AiRagCompileGraphMergeOptions options, IAiKnowledgeGraphMergeJudge? judge,
        ILogger logger, long userId, CancellationToken ct = default)
    {
        var fallback = new AiKnowledgeGraphSemanticMergeResult(entities.ToList(), relations.ToList(), 0, 0, false);
        if (!options.Enabled || entities.Count < 2 || judge is null)
        {
            return fallback;
        }

        var candidates = GraphEntityMergeCandidateScorer.FindCandidates(entities, options.CandidateThreshold);
        if (candidates.Count == 0)
        {
            return fallback with { CandidatePairs = 0 };
        }

        var canonical = GraphEntityMergeCandidateScorer.Canonicalize(entities);
        var charBudget = Math.Max(128, (int)(ModelContextCharBudget * Math.Clamp(options.BatchWindowUsage, 0.05, 0.5)));
        var batches = BatchCandidates(candidates, canonical, charBudget, MaxPairsPerBatch);

        var parent = Enumerable.Range(0, canonical.Count).ToArray();
        var mergedPairs = 0;
        var degraded = false;
        foreach (var batch in batches)
        {
            var inputs = batch.Select(item =>
            {
                var left = canonical[item.LeftIndex].Entity;
                var right = canonical[item.RightIndex].Entity;
                return new AiKnowledgeGraphMergePairInput(left.Name, right.Name, left.Type, right.Type);
            }).ToArray();

            AiKnowledgeGraphMergeJudgeResult result;
            try
            {
                result = await judge.JudgeAsync(inputs, userId, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                degraded = true;
                Log.JudgeBatchException(logger, ex, batch.Count);
                continue;
            }

            if (result is not { Succeeded: true })
            {
                degraded = true;
                Log.JudgeBatchFailed(logger, batch.Count, result?.Error ?? "裁决未成功");
                continue;
            }

            var seenIndices = new HashSet<int>();
            foreach (var judgment in result.Judgments)
            {
                if (judgment.Index < 0 || judgment.Index >= batch.Count || !seenIndices.Add(judgment.Index))
                {
                    continue;
                }
                if (!judgment.Duplicated)
                {
                    continue;
                }
                var candidate = batch[judgment.Index];
                var leftIndex = candidate.LeftIndex;
                var rightIndex = candidate.RightIndex;
                var keepLeft = PreferLeft(canonical, leftIndex, rightIndex, judgment.Merged);
                var survivor = Find(parent, keepLeft ? leftIndex : rightIndex);
                var absorbed = Find(parent, keepLeft ? rightIndex : leftIndex);
                if (survivor != absorbed)
                {
                    parent[absorbed] = survivor;
                    mergedPairs++;
                }
            }
        }

        var groups = new Dictionary<int, List<int>>();
        for (var i = 0; i < canonical.Count; i++)
        {
            var root = Find(parent, i);
            if (!groups.TryGetValue(root, out var members))
            {
                members = new List<int>();
                groups[root] = members;
            }
            members.Add(i);
        }

        var rootByCanonicalIndex = Enumerable.Range(0, canonical.Count)
            .ToDictionary(i => i, i => Find(parent, i));
        var rawToRoot = new Dictionary<(string Norm, string Type), int>();
        for (var i = 0; i < entities.Count; i++)
        {
            var norm = AiKnowledgeGraphNormalizer.NormalizeName(entities[i].Name);
            var type = AiKnowledgeGraphNormalizer.NormalizeType(entities[i].Type);
            rawToRoot[(norm, type)] = FindCanonicalIndex(canonical, norm, type, rootByCanonicalIndex);
        }

        var mergedEntities = new List<AiKnowledgeExtractedEntity>();
        var redirect = new Dictionary<(string Norm, string Type), (string Name, string Type)>();
        foreach (var group in groups.Values.OrderBy(members => members.Min()))
        {
            var rootIndex = group.Min();
            var rootEntity = canonical[rootIndex].Entity;
            var rawMembers = entities
                .Where(e => rawToRoot[(AiKnowledgeGraphNormalizer.NormalizeName(e.Name),
                    AiKnowledgeGraphNormalizer.NormalizeType(e.Type))] == Find(parent, rootIndex))
                .ToList();
            var aliases = rawMembers
                .SelectMany(item => new[] { item.Name }.Concat(item.Aliases))
                .Where(alias => !string.IsNullOrWhiteSpace(alias))
                .Select(alias => alias.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var description = MergeDescriptionUnion(rawMembers.Select(item => item.Description),
                AiKnowledgeEntity.MaxDescriptionLength);
            var evidence = rawMembers.SelectMany(item => item.EvidenceChunkIds).Distinct().Order().ToArray();
            mergedEntities.Add(new AiKnowledgeExtractedEntity(rootEntity.Name, rootEntity.Type,
                aliases, description, evidence));

            foreach (var memberIndex in group)
            {
                var key = (canonical[memberIndex].NormalizedName, canonical[memberIndex].Type);
                redirect[key] = (rootEntity.Name, rootEntity.Type);
            }
        }

        var rewrittenRelations = new List<AiKnowledgeExtractedRelation>(relations.Count);
        foreach (var relation in relations)
        {
            var source = ResolveEndpoint(redirect, relation.SourceName, relation.SourceType);
            var target = ResolveEndpoint(redirect, relation.TargetName, relation.TargetType);
            if (string.Equals(source.Name, target.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(source.Type, target.Type, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            rewrittenRelations.Add(relation with
            {
                SourceName = source.Name,
                SourceType = source.Type,
                TargetName = target.Name,
                TargetType = target.Type
            });
        }

        Log.MergeSummary(logger, candidates.Count, mergedPairs, degraded);
        return new AiKnowledgeGraphSemanticMergeResult(mergedEntities, rewrittenRelations,
            candidates.Count, mergedPairs, degraded);
    }

    /// <summary>按字符窗口预算切分候选对：每批最少 1 对、最多 50 对，批次内保持候选分数顺序。</summary>
    public static List<List<GraphEntityMergeCandidate>> BatchCandidates(
        IReadOnlyList<GraphEntityMergeCandidate> candidates,
        IReadOnlyList<(string NormalizedName, string Type, AiKnowledgeExtractedEntity Entity)> canonical,
        int charBudget, int maxPairsPerBatch = MaxPairsPerBatch)
    {
        var batches = new List<List<GraphEntityMergeCandidate>>();
        var current = new List<GraphEntityMergeCandidate>();
        var usedChars = 0;
        var maxPairs = Math.Clamp(maxPairsPerBatch, 1, MaxPairsPerBatch);
        foreach (var candidate in candidates)
        {
            if (candidate.LeftIndex >= canonical.Count || candidate.RightIndex >= canonical.Count)
            {
                continue;
            }
            var left = canonical[candidate.LeftIndex].Entity;
            var right = canonical[candidate.RightIndex].Entity;
            var cost = left.Name.Length + right.Name.Length + left.Type.Length + right.Type.Length + PairPromptOverheadChars;
            if (current.Count > 0 && (current.Count >= maxPairs || usedChars + cost > charBudget))
            {
                batches.Add(current);
                current = new List<GraphEntityMergeCandidate>();
                usedChars = 0;
            }
            current.Add(candidate);
            usedChars += cost;
        }
        if (current.Count > 0)
        {
            batches.Add(current);
        }
        return batches;
    }

    /// <summary>
    /// 描述保真并集：分句去重拼接；超预算时优先保留含数字/日期/单位的子句，并确保各数字 token 不丢失。
    /// </summary>
    public static string? MergeDescriptionUnion(IEnumerable<string?> descriptions, int maxLength = 1_024)
    {
        var limit = Math.Max(16, maxLength);
        var numericClauses = new List<string>();
        var plainClauses = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var description in descriptions)
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                continue;
            }
            foreach (var part in description.Split(['；', ';', '。', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var clause = part.Trim();
                if (clause.Length > 0 && seen.Add(clause))
                {
                    if (NumericTokenPattern.IsMatch(clause))
                    {
                        numericClauses.Add(clause);
                    }
                    else
                    {
                        plainClauses.Add(clause);
                    }
                }
            }
        }

        var selected = new List<string>();
        var used = 0;
        var capacity = limit;
        foreach (var clause in numericClauses)
        {
            if (TryAppend(clause, selected, ref used, capacity))
            {
                continue;
            }
            // 超长数字子句放不下整句时退化为裸数字/单位 token 追加，仍优先保住数字信息。
            var tokens = NumericTokenPattern.Matches(clause).Select(match => match.Value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(token => !selected.Any(existing => existing.Contains(token, StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            if (tokens.Length > 0)
            {
                TryAppend(string.Join(' ', tokens), selected, ref used, capacity);
            }
        }
        foreach (var clause in plainClauses)
        {
            TryAppend(clause, selected, ref used, capacity);
        }

        var result = string.Join('；', selected);
        return result.Length == 0 ? null : result.Length <= limit ? result : result[..limit];
    }

    private static bool TryAppend(string clause, List<string> selected, ref int used, int capacity)
    {
        var cost = clause.Length + (selected.Count > 0 ? 1 : 0);
        if (used + cost > capacity)
        {
            return false;
        }
        selected.Add(clause);
        used += cost;
        return true;
    }

    private static bool PreferLeft(
        List<(string NormalizedName, string Type, AiKnowledgeExtractedEntity Entity)> canonical,
        int leftIndex, int rightIndex, string? merged)
    {
        var mergedNorm = AiKnowledgeGraphNormalizer.NormalizeName(merged);
        if (mergedNorm.Length == 0)
        {
            return true;
        }
        var leftMatches = MatchesEntity(canonical[leftIndex].Entity, mergedNorm);
        var rightMatches = MatchesEntity(canonical[rightIndex].Entity, mergedNorm);
        return leftMatches || !rightMatches;
    }

    private static bool MatchesEntity(AiKnowledgeExtractedEntity entity, string mergedNorm)
        => string.Equals(AiKnowledgeGraphNormalizer.NormalizeName(entity.Name), mergedNorm, StringComparison.Ordinal)
           || entity.Aliases.Any(alias =>
               string.Equals(AiKnowledgeGraphNormalizer.NormalizeName(alias), mergedNorm, StringComparison.Ordinal));

    private static (string Name, string Type) ResolveEndpoint(
        Dictionary<(string Norm, string Type), (string Name, string Type)> redirect,
        string name, string type)
    {
        var key = (AiKnowledgeGraphNormalizer.NormalizeName(name), AiKnowledgeGraphNormalizer.NormalizeType(type));
        return redirect.TryGetValue(key, out var mapped) ? mapped : (name, type);
    }

    private static int Find(int[] parent, int node)
    {
        var current = node;
        while (parent[current] != current)
        {
            parent[current] = parent[parent[current]];
            current = parent[current];
        }
        return current;
    }

    private static int FindCanonicalIndex(
        List<(string NormalizedName, string Type, AiKnowledgeExtractedEntity Entity)> canonical,
        string norm, string type, Dictionary<int, int> rootByCanonicalIndex)
    {
        for (var i = 0; i < canonical.Count; i++)
        {
            if (string.Equals(canonical[i].NormalizedName, norm, StringComparison.Ordinal)
                && string.Equals(canonical[i].Type, type, StringComparison.Ordinal))
            {
                return rootByCanonicalIndex[i];
            }
        }
        return 0;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "图谱合并裁决批次异常，降级保留该批双实体：count={Count}")]
        public static partial void JudgeBatchException(ILogger logger, Exception exception, int count);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "图谱合并裁决批次失败，降级保留该批双实体：count={Count}, error={Error}")]
        public static partial void JudgeBatchFailed(ILogger logger, int count, string error);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "图谱语义合并汇总：candidatePairs={CandidatePairs}, mergedPairs={MergedPairs}, degraded={Degraded}")]
        public static partial void MergeSummary(ILogger logger, int candidatePairs, int mergedPairs, bool degraded);
    }
}
