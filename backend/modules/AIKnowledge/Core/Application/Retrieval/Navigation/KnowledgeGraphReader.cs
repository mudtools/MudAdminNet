using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Navigation;

/// <summary>
/// 图谱只读读取：从实体出发做有界跳数邻接遍历、按三元组查询本体断言。
/// 未启用/未编译统一返回 <c>Compiled=false</c> 与可读状态，工具侧据此回退向量检索；
/// 越权证据在证据加载处剔除（不可见库、隐藏父行、未就绪文档、空正文块），只计指标不外泄。
/// </summary>
public sealed partial class KnowledgeGraphReader(
    IAiKnowledgeGraphQueryStore graphStore,
    IAiKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    IOptions<AiRagOptions> ragOptions,
    ILogger<KnowledgeGraphReader> logger) : IKnowledgeGraphReader
{
    /// <summary>缺省遍历跳数（未传 depth 时）。</summary>
    public const int DefaultDepth = 1;

    /// <summary>单次返回的证据片段条数硬上限。</summary>
    private const int MaxEvidencePerCall = 50;

    /// <summary>证据片段摘要截断长度。</summary>
    private const int SnippetChars = 240;

    /// <summary>断言拉取上限（内存过滤前）。</summary>
    private const int AssertionFetchLimit = 500;

    /// <summary>断言返回上限。</summary>
    private const int MaxAssertionsPerCall = 50;

    /// <summary>未启用图谱/本体。</summary>
    private const string StatusNotEnabled = "not_enabled";

    /// <summary>已启用但尚无编译产物。</summary>
    private const string StatusNotCompiled = "not_compiled";

    /// <summary>正常返回。</summary>
    private const string StatusOk = "ok";

    public async Task<KnowledgeGraphExploreResult> ExploreAsync(KnowledgeGraphQuery query,
        CancellationToken ct = default)
    {
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.ReadBit, ct);
        var knowledge = await knowledgeStore.GetAsync(query.KnowledgeId, ct);
        var options = ragOptions.Value;
        // 与结构导航、原文读取同口径：库停用后不得再透出图谱产物。
        if (knowledge is null || knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            return NotCompiled(StatusNotCompiled, "知识库不可用");
        }

        if (!(knowledge.GraphEnabled ?? options.Compile.GraphEnabled))
        {
            return NotCompiled(StatusNotEnabled, "该知识库未开启图谱抽取");
        }

        var anyEntity = await graphStore.ListEntitiesAsync(query.KnowledgeId, null, 1, ct);
        if (anyEntity.Count == 0)
        {
            return NotCompiled(StatusNotCompiled, "该知识库尚无图谱产物");
        }

        var entityName = AiKnowledgeGraphNormalizer.NormalizeName(query.Entity);
        if (entityName.Length == 0)
        {
            return new KnowledgeGraphExploreResult(true, StatusOk, "未提供起点实体，无法展开关系", [], [], []);
        }

        var depth = query.Depth <= 0 ? DefaultDepth : Math.Min(query.Depth, Math.Max(1, options.Navigate.MaxDepth));
        var maxNodes = Math.Max(1, options.Navigate.MaxNodesPerCall);
        var seeds = await graphStore.ListEntitiesAsync(query.KnowledgeId, entityName, maxNodes, ct);
        if (seeds.Count == 0)
        {
            return new KnowledgeGraphExploreResult(true, StatusOk, $"未找到实体：{query.Entity}", [], [], []);
        }

        var entities = new Dictionary<EntityKey, EntityAccumulator>();
        var evidenceIds = new HashSet<long>();
        var edges = new Dictionary<EdgeKey, EdgeAccumulator>();
        foreach (var seed in seeds)
        {
            AddEntity(entities, seed.Name, seed.Type, seed.Description, seed.Aliases, seed.Id);
        }

        var visited = entities.Keys.ToHashSet();
        var frontier = entities.Keys.Select(key => key.NormalizedName).Distinct(StringComparer.Ordinal).ToList();
        var truncated = false;
        for (var hop = 0; hop < depth && frontier.Count > 0; hop++)
        {
            var rows = await graphStore.ListEdgesAsync(query.KnowledgeId, frontier, query.RelationType,
                Math.Max(1, maxNodes * 8), ct);
            var next = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                var source = AddEntity(entities, row.SourceName, row.SourceType, null, null, row.SourceEntityId);
                var target = AddEntity(entities, row.TargetName, row.TargetType, null, null, row.TargetEntityId);
                var edgeKey = new EdgeKey(source.Key, target.Key,
                    AiKnowledgeGraphNormalizer.NormalizeRelationType(row.RelationType));
                var weight = edges.TryGetValue(edgeKey, out var existing)
                    ? Math.Max(existing.Weight, row.Weight)
                    : row.Weight;
                edges[edgeKey] = new EdgeAccumulator(source.RepresentativeId, target.RepresentativeId, weight);
                foreach (var chunkId in row.EvidenceChunkIds)
                {
                    evidenceIds.Add(chunkId);
                }

                if (visited.Add(source.Key))
                {
                    next.Add(source.Key.NormalizedName);
                }
                if (visited.Add(target.Key))
                {
                    next.Add(target.Key.NormalizedName);
                }
            }

            frontier = next.ToList();
            if (frontier.Count > 0 && entities.Count >= maxNodes * 8)
            {
                truncated = true;
                break;
            }
        }

        var entityItems = entities.Values.Take(maxNodes).Select(item => item.ToContract()).ToList();
        var edgeItems = edges.Take(Math.Max(1, maxNodes * 4)).Select(pair => pair.Value.ToContract(pair.Key)).ToList();
        var evidence = await LoadEvidenceAsync(query.KnowledgeId, evidenceIds.Take(MaxEvidencePerCall).ToList(), ct);
        var message = truncated ? "结果已按跳数/节点数收敛，可缩小实体或跳数范围重试" : null;
        return new KnowledgeGraphExploreResult(true, StatusOk, message, entityItems, edgeItems, evidence);
    }

    public async Task<KnowledgeOntologyResult> TraverseAsync(KnowledgeOntologyQuery query,
        CancellationToken ct = default)
    {
        await accessGuard.EnsureAsync(query.KnowledgeId, AiKnowledgeResourceAccess.ReadBit, ct);
        var knowledge = await knowledgeStore.GetAsync(query.KnowledgeId, ct);
        var options = ragOptions.Value;
        // 与结构导航、原文读取同口径：库停用后不得再透出本体产物。
        if (knowledge is null || knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            return NotCompiledOntology(StatusNotCompiled, "知识库不可用");
        }

        if (!(knowledge.OntologyEnabled ?? options.Compile.OntologyEnabled))
        {
            return NotCompiledOntology(StatusNotEnabled, "该知识库未开启本体抽取");
        }

        var anyAssertion = await graphStore.ListAssertionsAsync(query.KnowledgeId, 1, ct);
        if (anyAssertion.Count == 0)
        {
            return NotCompiledOntology(StatusNotCompiled, "该知识库尚无本体产物");
        }

        var subjectKey = AiKnowledgeGraphNormalizer.NormalizeName(query.Subject);
        if (subjectKey.Length == 0)
        {
            return new KnowledgeOntologyResult(true, StatusOk, "未提供主语，无法匹配断言", []);
        }

        var predicateKey = AiKnowledgeGraphNormalizer.NormalizeName(query.Predicate);
        var objectKey = AiKnowledgeGraphNormalizer.NormalizeName(query.ObjectValue);
        var candidates = await graphStore.ListAssertionsAsync(query.KnowledgeId, AssertionFetchLimit, ct);
        var matched = new Dictionary<AssertionKey, AssertionAccumulator>();
        foreach (var row in candidates)
        {
            var normalizedSubject = AiKnowledgeGraphNormalizer.NormalizeName(row.Subject);
            if (!normalizedSubject.Contains(subjectKey, StringComparison.Ordinal))
            {
                continue;
            }
            if (predicateKey.Length > 0
                && !AiKnowledgeGraphNormalizer.NormalizeName(row.Predicate).Contains(predicateKey,
                    StringComparison.Ordinal))
            {
                continue;
            }
            if (objectKey.Length > 0
                && !AiKnowledgeGraphNormalizer.NormalizeName(row.ObjectValue).Contains(objectKey,
                    StringComparison.Ordinal))
            {
                continue;
            }

            var key = new AssertionKey(normalizedSubject,
                AiKnowledgeGraphNormalizer.NormalizeName(row.Predicate),
                AiKnowledgeGraphNormalizer.NormalizeName(row.ObjectValue));
            if (!matched.TryGetValue(key, out var accumulator))
            {
                accumulator = new AssertionAccumulator(row.Subject, row.Predicate, row.ObjectValue);
                matched[key] = accumulator;
            }
            foreach (var chunkId in row.EvidenceChunkIds)
            {
                accumulator.AddEvidence(chunkId);
            }
        }

        if (matched.Count == 0)
        {
            return new KnowledgeOntologyResult(true, StatusOk, "没有匹配的本体断言", []);
        }

        var evidenceIds = matched.Values.SelectMany(item => item.EvidenceChunkIds)
            .Where(id => id > 0).Distinct().Take(MaxEvidencePerCall).ToList();
        var evidenceByChunk = (await LoadEvidenceAsync(query.KnowledgeId, evidenceIds, ct))
            .GroupBy(item => item.ChunkId)
            .ToDictionary(group => group.Key, group => group.First());

        var assertions = matched.Values.Take(MaxAssertionsPerCall).Select(item =>
        {
            var items = item.EvidenceChunkIds.Where(evidenceByChunk.ContainsKey).Select(id => evidenceByChunk[id]);
            return new KnowledgeOntologyAssertion(item.Subject, item.Predicate, item.ObjectValue, items.ToList());
        }).ToList();
        var skipped = matched.Count - assertions.Count;
        var message = skipped > 0 ? $"结果已收敛，仅返回前 {MaxAssertionsPerCall} 条" : null;
        return new KnowledgeOntologyResult(true, StatusOk, message, assertions);
    }

    private async Task<IReadOnlyList<KnowledgeGraphEvidence>> LoadEvidenceAsync(long knowledgeId,
        List<long> chunkIds, CancellationToken ct)
    {
        if (chunkIds.Count == 0)
        {
            return [];
        }
        var visibility = await accessGuard.GetVisibilityPredicateAsync(AiKnowledgeResourceAccess.ReadBit, ct);
        var batch = await graphStore.LoadEvidenceAsync(knowledgeId, chunkIds, visibility, ct);
        if (batch.RemovedCount > 0)
        {
            Log.LogGraphEvidenceDropped(logger, knowledgeId, batch.RemovedCount);
            AiKnowledgeMetrics.ScopeViolationCount.Add(batch.RemovedCount);
        }

        return batch.Rows.Select(row => new KnowledgeGraphEvidence(row.ChunkId, row.DocumentId, knowledgeId,
            row.KnowledgeName, row.ChunkNo, row.FileName, row.DocumentCode, row.Heading,
            Snippet(row.Content))).ToList();
    }

    private static EntityHit AddEntity(Dictionary<EntityKey, EntityAccumulator> entities, string name, string type,
        string? description, IReadOnlyList<string>? aliases, long representativeId)
    {
        var normalizedName = AiKnowledgeGraphNormalizer.NormalizeName(name);
        var normalizedType = AiKnowledgeGraphNormalizer.NormalizeType(type);
        var key = new EntityKey(normalizedName, normalizedType);
        if (!entities.TryGetValue(key, out var accumulator))
        {
            accumulator = new EntityAccumulator(name, normalizedName, normalizedType, representativeId);
            entities[key] = accumulator;
        }
        accumulator.Merge(aliases, description);
        return new EntityHit(key, representativeId);
    }

    private static string Snippet(string content)
        => content.Length <= SnippetChars ? content : content[..SnippetChars] + "…";

    private static KnowledgeGraphExploreResult NotCompiled(string status, string message)
        => new(false, status, message, [], [], []);

    private static KnowledgeOntologyResult NotCompiledOntology(string status, string message)
        => new(false, status, message, []);

    private readonly record struct EntityKey(string NormalizedName, string Type);

    private readonly record struct EntityHit(EntityKey Key, long RepresentativeId);

    private readonly record struct EdgeKey(EntityKey Source, EntityKey Target, string RelationType);

    private readonly record struct AssertionKey(string Subject, string Predicate, string Object);

    /// <summary>实体聚合累加器：跨文档同名同类型合并别名并集与最长描述，代表主键取首见行。</summary>
    private sealed class EntityAccumulator(string name, string normalizedName, string type, long representativeId)
    {
        private readonly HashSet<string> _aliases = new(StringComparer.Ordinal);
        private string? _description;

        public void Merge(IReadOnlyList<string>? aliases, string? description)
        {
            if (aliases is not null)
            {
                foreach (var alias in aliases)
                {
                    var normalized = AiKnowledgeGraphNormalizer.NormalizeName(alias);
                    if (normalized.Length > 0
                        && !string.Equals(normalized, normalizedName, StringComparison.Ordinal))
                    {
                        _aliases.Add(alias);
                    }
                }
            }
            if (!string.IsNullOrWhiteSpace(description)
                && (_description is null || description.Length > _description.Length))
            {
                _description = description;
            }
        }

        public KnowledgeGraphEntity ToContract()
            => new(representativeId, name, type, _description,
                _aliases.Count == 0 ? null : [.. _aliases.Order(StringComparer.Ordinal)]);
    }

    /// <summary>边聚合累加器：权重取大，端点主键取首见行的代表实体。</summary>
    private sealed class EdgeAccumulator(long sourceEntityId, long targetEntityId, double weight)
    {
        public long SourceEntityId { get; } = sourceEntityId;

        public long TargetEntityId { get; } = targetEntityId;

        public double Weight { get; } = weight;

        public KnowledgeGraphEdge ToContract(EdgeKey key)
            => new(SourceEntityId, TargetEntityId, key.RelationType, Weight);
    }

    /// <summary>断言聚合累加器：证据分段并集去重。</summary>
    private sealed class AssertionAccumulator(string subject, string predicate, string objectValue)
    {
        private readonly HashSet<long> _evidence = [];

        public IReadOnlyList<long> EvidenceChunkIds => [.. _evidence.Order()];

        public string ObjectValue { get; } = objectValue;

        public string Predicate { get; } = predicate;

        public string Subject { get; } = subject;

        public void AddEvidence(long chunkId)
        {
            if (chunkId > 0)
            {
                _evidence.Add(chunkId);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "图谱证据存在越权/不可见命中，已剔除：knowledgeId={KnowledgeId}, removed={RemovedCount}")]
        public static partial void LogGraphEvidenceDropped(ILogger logger, long knowledgeId, int removedCount);
    }
}
