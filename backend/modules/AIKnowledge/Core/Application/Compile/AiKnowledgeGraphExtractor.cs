using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>图谱抽取结果：实体与关系（关系端点仍为实体名，由持久化层解析为主键）。</summary>
public sealed record AiKnowledgeGraphExtraction(
    IReadOnlyList<AiKnowledgeEntity> Entities,
    IReadOnlyList<AiKnowledgeExtractedRelation> Relations,
    bool Skipped);

/// <summary>本体抽取结果。</summary>
public sealed record AiKnowledgeOntologyExtraction(
    IReadOnlyList<AiKnowledgeOntologyAssertion> Assertions,
    bool Skipped);

/// <summary>
/// 图谱/本体抽取编排：调用 AI 侧端口抽取，按归一化键去重合并、绑定关系端点并收敛上限。
/// <para>
/// 端口缺失、模型返回降级注记或调用异常都只降级（<see cref="AiKnowledgeGraphExtraction.Skipped"/> /
/// <see cref="AiKnowledgeOntologyExtraction.Skipped"/> + 指标 + 日志），绝不抛异常阻断编译；
/// 文本检索产物（结构树/页索引/Wiki）不受影响。
/// </para>
/// </summary>
public sealed partial class AiKnowledgeGraphExtractor(
    IEnumerable<IAiKnowledgeEntityRelationExtractor> entityRelationExtractors,
    IEnumerable<IAiKnowledgeOntologyExtractor> ontologyExtractors,
    IEnumerable<IAiKnowledgeGraphMergeJudge> mergeJudges,
    IOptions<AiRagOptions> ragOptions,
    ILogger<AiKnowledgeGraphExtractor> logger)
{
    /// <summary>单文档断言上限（防爆常量；与实体/关网络上限同性质，不新增配置键）。</summary>
    private const int MaxAssertionsPerDoc = 500;

    /// <summary>抽取实体与关系；<paramref name="maxEntities"/> / <paramref name="maxRelations"/> 来自库级/全局护栏。</summary>
    public async Task<AiKnowledgeGraphExtraction> ExtractGraphAsync(long knowledgeId, long documentId,
        long ownerUserId, string title, IReadOnlyList<AiKnowledgeCompileChunkView> chunks,
        int maxEntities, int maxRelations, CancellationToken ct = default)
    {
        var extractor = entityRelationExtractors.FirstOrDefault();
        if (extractor is null)
        {
            AiKnowledgeMetrics.OnGraphExtractSkip(AiKnowledgeCompileState.StageGraph);
            Log.GraphPortMissing(logger);
            return new AiKnowledgeGraphExtraction([], [], true);
        }

        AiKnowledgeEntityRelationResult result;
        try
        {
            result = await extractor.ExtractAsync(new AiKnowledgeEntityRelationRequest(ownerUserId, title,
                ToExtractionChunks(chunks), maxEntities, maxRelations), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            AiKnowledgeMetrics.OnGraphExtractSkip(AiKnowledgeCompileState.StageGraph);
            Log.GraphExtractFailed(logger, exception, documentId);
            return new AiKnowledgeGraphExtraction([], [], true);
        }

        if (!string.IsNullOrWhiteSpace(result.Note))
        {
            // 模型侧降级注记：保留已抽取内容，但标记降级供健康视图展示。
            AiKnowledgeMetrics.OnGraphExtractSkip(AiKnowledgeCompileState.StageGraph);
            Log.GraphDegraded(logger, documentId, result.Note);
        }

        var semantic = await AiKnowledgeGraphSemanticMerger.MergeAsync(result.Entities, result.Relations,
            ragOptions.Value.Compile.GraphMerge, mergeJudges.FirstOrDefault(), logger, ownerUserId, ct).ConfigureAwait(false);
        var entities = MergeEntities(knowledgeId, documentId, semantic.Entities, maxEntities);
        var relations = BindRelations(semantic.Relations, entities, maxRelations);
        return new AiKnowledgeGraphExtraction(entities, relations,
            Skipped: !string.IsNullOrWhiteSpace(result.Note));
    }

    /// <summary>抽取本体断言。</summary>
    public async Task<AiKnowledgeOntologyExtraction> ExtractOntologyAsync(long knowledgeId, long documentId,
        long ownerUserId, string title, IReadOnlyList<AiKnowledgeCompileChunkView> chunks,
        CancellationToken ct = default)
    {
        var extractor = ontologyExtractors.FirstOrDefault();
        if (extractor is null)
        {
            AiKnowledgeMetrics.OnGraphExtractSkip(AiKnowledgeCompileState.StageOntology);
            Log.OntologyPortMissing(logger);
            return new AiKnowledgeOntologyExtraction([], true);
        }

        AiKnowledgeOntologyResult result;
        try
        {
            result = await extractor.ExtractAsync(new AiKnowledgeOntologyRequest(ownerUserId, title,
                ToExtractionChunks(chunks)), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            AiKnowledgeMetrics.OnGraphExtractSkip(AiKnowledgeCompileState.StageOntology);
            Log.OntologyExtractFailed(logger, exception, documentId);
            return new AiKnowledgeOntologyExtraction([], true);
        }

        if (!string.IsNullOrWhiteSpace(result.Note))
        {
            AiKnowledgeMetrics.OnGraphExtractSkip(AiKnowledgeCompileState.StageOntology);
            Log.OntologyDegraded(logger, documentId, result.Note);
        }

        var assertions = MergeAssertions(knowledgeId, documentId, result.Assertions);
        return new AiKnowledgeOntologyExtraction(assertions,
            Skipped: !string.IsNullOrWhiteSpace(result.Note));
    }

    private static AiKnowledgeExtractionChunk[] ToExtractionChunks(IReadOnlyList<AiKnowledgeCompileChunkView> chunks)
        => chunks.Select(chunk => new AiKnowledgeExtractionChunk(chunk.ChunkId, chunk.ChunkNo, chunk.Heading,
            chunk.Content)).ToArray();

    /// <summary>
    /// 实体合并：按 <c>(normalized_name, type)</c> 去重，首见名为展示名，别名并集，描述取最长；
    /// 按首见顺序截断到上限，保证同一输入产出确定。
    /// </summary>
    private static List<AiKnowledgeEntity> MergeEntities(long knowledgeId, long documentId,
        List<AiKnowledgeExtractedEntity> extracted, int maxEntities)
    {
        if (extracted.Count == 0 || maxEntities <= 0)
        {
            return [];
        }

        var merged = new List<EntityAccumulator>();
        var index = new Dictionary<(string NormalizedName, string Type), EntityAccumulator>();
        foreach (var raw in extracted)
        {
            var normalized = AiKnowledgeGraphNormalizer.NormalizeName(raw.Name);
            if (normalized.Length == 0)
            {
                continue;
            }
            var type = AiKnowledgeGraphNormalizer.NormalizeType(raw.Type);
            if (!index.TryGetValue((normalized, type), out var accumulator))
            {
                accumulator = new EntityAccumulator(raw.Name, type);
                index[(normalized, type)] = accumulator;
                merged.Add(accumulator);
            }
            else
            {
                // 同名重复项的原始名是有效别名（大小写/空白差异），并入别名集合。
                accumulator.AddAlias(raw.Name);
            }
            accumulator.AddDescription(raw.Description);
            foreach (var alias in raw.Aliases)
            {
                accumulator.AddAlias(alias);
            }
        }

        return merged
            .Take(maxEntities)
            .Select(item => AiKnowledgeEntity.Create(knowledgeId, documentId, item.Name, item.Type,
                item.Aliases.ToArray(), item.Description))
            .ToList();
    }

    /// <summary>
    /// 关系绑定：端点按 <c>(normalized_name, type)</c> 解析到已截断的实体集合；
    /// 未绑定/自环丢弃，按四元组去重（权重取大、证据并集），首见顺序截断到上限。
    /// </summary>
    private static List<AiKnowledgeExtractedRelation> BindRelations(
        List<AiKnowledgeExtractedRelation> extracted, List<AiKnowledgeEntity> entities,
        int maxRelations)
    {
        if (extracted.Count == 0 || entities.Count == 0 || maxRelations <= 0)
        {
            return [];
        }

        var entityIndex = entities
            .GroupBy(entity => (entity.NormalizedName, entity.Type))
            .ToDictionary(group => group.Key, group => group.First());
        var merged = new List<RelationAccumulator>();
        var index = new Dictionary<RelationKey, RelationAccumulator>();
        foreach (var raw in extracted)
        {
            var sourceKey = (AiKnowledgeGraphNormalizer.NormalizeName(raw.SourceName),
                AiKnowledgeGraphNormalizer.NormalizeType(raw.SourceType));
            var targetKey = (AiKnowledgeGraphNormalizer.NormalizeName(raw.TargetName),
                AiKnowledgeGraphNormalizer.NormalizeType(raw.TargetType));
            if (string.IsNullOrEmpty(sourceKey.Item1) || string.IsNullOrEmpty(targetKey.Item1)
                || sourceKey.Equals(targetKey)
                || !entityIndex.ContainsKey(sourceKey) || !entityIndex.ContainsKey(targetKey))
            {
                continue;
            }
            var relationType = AiKnowledgeGraphNormalizer.NormalizeRelationType(raw.RelationType);
            var key = new RelationKey(sourceKey, targetKey, relationType);
            if (!index.TryGetValue(key, out var accumulator))
            {
                accumulator = new RelationAccumulator(raw);
                index[key] = accumulator;
                merged.Add(accumulator);
                continue;
            }
            accumulator.Merge(raw);
        }

        return merged
            .Take(maxRelations)
            .Select(item => item.ToRelation())
            .ToList();
    }

    /// <summary>断言合并：按三元组归一化键去重（证据并集），首见顺序截断到上限。</summary>
    private static List<AiKnowledgeOntologyAssertion> MergeAssertions(long knowledgeId, long documentId,
        IReadOnlyList<AiKnowledgeExtractedAssertion> extracted)
    {
        if (extracted.Count == 0)
        {
            return [];
        }

        var merged = new List<AssertionAccumulator>();
        var index = new Dictionary<AssertionKey, AssertionAccumulator>();
        foreach (var raw in extracted)
        {
            var subject = AiKnowledgeGraphNormalizer.NormalizeName(raw.Subject);
            var predicate = AiKnowledgeGraphNormalizer.NormalizeName(raw.Predicate);
            var objectValue = AiKnowledgeGraphNormalizer.NormalizeName(raw.ObjectValue);
            if (subject.Length == 0 || predicate.Length == 0 || objectValue.Length == 0)
            {
                continue;
            }
            var key = new AssertionKey(subject, predicate, objectValue);
            if (!index.TryGetValue(key, out var accumulator))
            {
                accumulator = new AssertionAccumulator(raw);
                index[key] = accumulator;
                merged.Add(accumulator);
                continue;
            }
            accumulator.Merge(raw.EvidenceChunkIds);
        }

        return merged
            .Take(MaxAssertionsPerDoc)
            .Select(item => AiKnowledgeOntologyAssertion.Create(knowledgeId, documentId, item.Subject,
                item.Predicate, item.ObjectValue, item.EvidenceChunkIds))
            .ToList();
    }

    /// <summary>实体合并累加器：首见名为展示名，别名并集，描述取最长。</summary>
    private sealed class EntityAccumulator(string name, string type)
    {
        private readonly HashSet<string> _aliases = new(StringComparer.Ordinal);
        private string? _description;

        public string Name { get; } = name;

        public string Type { get; } = type;

        public string? Description => _description;

        public IReadOnlyCollection<string> Aliases => _aliases;

        public void AddAlias(string? alias)
        {
            if (!string.IsNullOrWhiteSpace(alias))
            {
                _aliases.Add(alias.Trim());
            }
        }

        public void AddDescription(string? description)
        {
            if (!string.IsNullOrWhiteSpace(description)
                && (Description is null || description.Trim().Length > Description.Trim().Length))
            {
                _description = description;
            }
        }
    }

    /// <summary>关系合并累加器：权重取大、证据并集。</summary>
    private sealed class RelationAccumulator
    {
        private readonly AiKnowledgeExtractedRelation _raw;
        private readonly HashSet<long> _evidence;
        private double _weight;

        public RelationAccumulator(AiKnowledgeExtractedRelation raw)
        {
            _raw = raw;
            _weight = raw.Weight;
            _evidence = [.. raw.EvidenceChunkIds];
        }

        public RelationAccumulator Merge(AiKnowledgeExtractedRelation other)
        {
            if (other.Weight > _weight)
            {
                _weight = other.Weight;
            }
            foreach (var chunkId in other.EvidenceChunkIds)
            {
                _evidence.Add(chunkId);
            }
            return this;
        }

        public AiKnowledgeExtractedRelation ToRelation()
        {
            var evidence = _evidence.Where(id => id > 0).Order().ToArray();
            return _raw with
            {
                Weight = Math.Clamp(_weight, 0d, 1d),
                EvidenceChunkIds = evidence
            };
        }
    }

    /// <summary>断言合并累加器：证据并集（升序去重）。</summary>
    private sealed class AssertionAccumulator
    {
        private readonly List<long> _evidence;

        public AssertionAccumulator(AiKnowledgeExtractedAssertion raw)
        {
            Subject = raw.Subject;
            Predicate = raw.Predicate;
            ObjectValue = raw.ObjectValue;
            _evidence = [.. raw.EvidenceChunkIds];
        }

        public string Subject { get; }

        public string Predicate { get; }

        public string ObjectValue { get; }

        public IReadOnlyList<long> EvidenceChunkIds => _evidence;

        public AssertionAccumulator Merge(IEnumerable<long> evidenceChunkIds)
        {
            foreach (var chunkId in evidenceChunkIds)
            {
                if (!_evidence.Contains(chunkId))
                {
                    _evidence.Add(chunkId);
                }
            }
            return this;
        }
    }

    private readonly record struct RelationKey(
        (string NormalizedName, string Type) Source,
        (string NormalizedName, string Type) Target,
        string RelationType);

    private readonly record struct AssertionKey(string Subject, string Predicate, string ObjectValue);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译图谱抽取端口未装配，本次降级为纯文本检索")]
        public static partial void GraphPortMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译图谱抽取失败，本次降级为纯文本检索：documentId={DocumentId}")]
        public static partial void GraphExtractFailed(ILogger logger, Exception exception, long documentId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识编译图谱抽取降级：documentId={DocumentId}, note={Note}")]
        public static partial void GraphDegraded(ILogger logger, long documentId, string note);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译本体抽取端口未装配，本次降级为纯文本检索")]
        public static partial void OntologyPortMissing(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "知识编译本体抽取失败，本次降级为纯文本检索：documentId={DocumentId}")]
        public static partial void OntologyExtractFailed(ILogger logger, Exception exception, long documentId);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "知识编译本体抽取降级：documentId={DocumentId}, note={Note}")]
        public static partial void OntologyDegraded(ILogger logger, long documentId, string note);
    }
}
