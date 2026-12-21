using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 句级引用归因（ALG-5 / FR-E.1）：把完整答案按句拆分后与本轮注入片段做向量相似度比对，
/// 逐句补候选 <c>[ID:n]</c> marker。
/// <para>
/// 写入点收敛：本类型只产出候选 marker，最终一律交由 <see cref="AiCitationBinder"/>
/// 回库校验可见性并重写为正式引用编号；越界/不可见片段由绑定层剔除。
/// 句内已含模型显式 <c>[ID:n]</c> 时以显式为准，不再补自动 marker，并记 Warning。
/// </para>
/// <para>比对按知识库的库级 Embedding 模型分组，跨模型向量不比较，避免维度与语义口径错位。</para>
/// </summary>
public sealed partial class AiSentenceCitationAnnotator(
    IAiKnowledgeRetrievalReadStore readStore,
    IEmbeddingClient embeddingClient,
    IOptionsMonitor<AiOptions> options,
    ILogger<AiSentenceCitationAnnotator> logger) : IAiSentenceCitationAnnotator
{
    /// <summary>单个可比分的注入片段：记录其在注入集合中的 0 基下标，marker 序号为下标 + 1。</summary>
    private sealed record AiCandidate(int Index, long ChunkId, string ModelKey, ReadOnlyMemory<float> Vector);

    public async Task<string> AnnotateAsync(AiSentenceCitationRequest request, CancellationToken ct = default)
    {
        var settings = options.CurrentValue.Rag;
        if (!settings.SentenceCitationEnabled
            || string.IsNullOrWhiteSpace(request.Answer)
            || request.Injected.Count == 0
            || request.Answer.Length > Math.Max(1, settings.SentenceCitationMaxAnswerChars))
        {
            return request.Answer;
        }

        try
        {
            return await AnnotateCoreAsync(request, settings, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogSentenceAnnotationFailed(logger, ex, request.Injected.Count);
            return request.Answer;
        }
    }

    private async Task<string> AnnotateCoreAsync(AiSentenceCitationRequest request, AiRagOptions settings,
        CancellationToken ct)
    {
        var minimumLength = Math.Max(1, settings.SentenceCitationMinSentenceChars);
        var eligible = AiAnswerSentences.Split(request.Answer)
            .Where(span => span.Text.Length >= minimumLength && AiAnswerSentences.ContainsCode(span) is false)
            .ToList();
        if (eligible.Count == 0)
        {
            return request.Answer;
        }

        var chunkIds = request.Injected
            .Select(static citation => citation.ChunkId)
            .Distinct()
            .ToArray();
        var vectors = await readStore.ListChunkVectorsAsync(chunkIds, ct);
        var knowledgeIds = request.Injected
            .Select(static citation => citation.KnowledgeId)
            .Distinct()
            .ToArray();
        var modelByKnowledge = (await readStore.ListEmbeddingTargetsAsync(knowledgeIds, ct))
            .ToDictionary(static target => target.KnowledgeId, static target => target.EmbeddingModelKey);

        var candidates = new List<AiCandidate>();
        var candidateByIndex = new Dictionary<int, AiCandidate>();
        var seenChunks = new HashSet<long>();
        for (var index = 0; index < request.Injected.Count; index++)
        {
            var citation = request.Injected[index];
            if (!seenChunks.Add(citation.ChunkId)
                || !vectors.TryGetValue(citation.ChunkId, out var vector)
                || vector.Length == 0
                || !modelByKnowledge.TryGetValue(citation.KnowledgeId, out var modelKey)
                || string.IsNullOrWhiteSpace(modelKey))
            {
                continue;
            }

            var candidate = new AiCandidate(index, citation.ChunkId, modelKey, vector);
            candidates.Add(candidate);
            candidateByIndex[index] = candidate;
        }

        if (candidates.Count == 0)
        {
            return request.Answer;
        }

        var modelKeys = candidates.Select(static candidate => candidate.ModelKey).Distinct(StringComparer.Ordinal).ToArray();
        var uniqueTexts = eligible.Select(static span => span.Text).Distinct(StringComparer.Ordinal).ToArray();
        var vectorByText = new Dictionary<string, Dictionary<string, ReadOnlyMemory<float>>>(
            StringComparer.Ordinal);
        foreach (var modelKey in modelKeys)
        {
            var dimension = candidates.First(candidate => candidate.ModelKey == modelKey).Vector.Length;
            var embedded = await EmbedSentencesAsync(request.UserId, modelKey, dimension, uniqueTexts, ct);
            for (var i = 0; i < uniqueTexts.Length; i++)
            {
                if (!vectorByText.TryGetValue(uniqueTexts[i], out var byModel))
                {
                    byModel = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
                    vectorByText[uniqueTexts[i]] = byModel;
                }

                if (embedded[i].Length == dimension)
                {
                    byModel[modelKey] = embedded[i];
                }
            }
        }

        var annotations = new List<(int Position, string Markers)>();
        var applied = 0;
        foreach (var span in eligible)
        {
            var explicitIds = AiCitationBinder.ExtractCitedIds(span.Text);
            var explicitChunks = new HashSet<long>();
            foreach (var id in explicitIds)
            {
                if (id >= 1 && id <= request.Injected.Count)
                {
                    explicitChunks.Add(request.Injected[id - 1].ChunkId);
                }
            }

            IReadOnlyDictionary<string, ReadOnlyMemory<float>> sentenceVectors = vectorByText[span.Text];
            var picks = SelectCandidates(sentenceVectors, candidates, candidateByIndex, explicitChunks,
                settings);
            if (picks.Count == 0)
            {
                continue;
            }

            if (explicitIds.Count > 0)
            {
                Log.LogSentenceCitationConflict(logger, span.Start, explicitIds.Count, picks.Count);
                continue;
            }

            var markers = string.Join(string.Empty, picks.Select(static pick => $"[ID:{pick + 1}]"));
            annotations.Add((span.ContentEnd, markers));
            applied += picks.Count;
        }

        if (annotations.Count == 0)
        {
            return request.Answer;
        }

        Log.LogSentenceCitationApplied(logger, eligible.Count, applied);
        var annotated = request.Answer;
        foreach (var (position, markers) in annotations.OrderByDescending(static item => item.Position))
        {
            annotated = annotated.Insert(position, markers);
        }

        return annotated;
    }

    /// <summary>
    /// 阈值递减选片：从起始阈值开始逐轮放宽（×系数），直到下限；每轮补足仍未选满的候选。
    /// 返回按相似度降序、去重后的注入下标，最多 <see cref="AiRagOptions.SentenceCitationMaxPerSentence"/> 条。
    /// </summary>
    private static List<int> SelectCandidates(
        IReadOnlyDictionary<string, ReadOnlyMemory<float>> vectorByModel, List<AiCandidate> candidates,
        IReadOnlyDictionary<int, AiCandidate> candidateByIndex, HashSet<long> explicitChunks,
        AiRagOptions settings)
    {
        var scored = new List<(int Index, double Score)>(candidates.Count);
        foreach (var candidate in candidates)
        {
            if (explicitChunks.Contains(candidate.ChunkId)
                || !vectorByModel.TryGetValue(candidate.ModelKey, out var sentenceVector))
            {
                continue;
            }

            var score = Cosine(sentenceVector.Span, candidate.Vector.Span);
            if (double.IsFinite(score))
            {
                scored.Add((candidate.Index, score));
            }
        }

        scored.Sort(static (left, right) =>
        {
            var byScore = right.Score.CompareTo(left.Score);
            return byScore != 0 ? byScore : left.Index.CompareTo(right.Index);
        });
        var limit = Math.Clamp(settings.SentenceCitationMaxPerSentence, 1, 8);
        var threshold = Math.Clamp(settings.SentenceCitationThreshold, 0, 1);
        var floor = Math.Clamp(settings.SentenceCitationMinThreshold, 0, threshold);
        var factor = settings.SentenceCitationThresholdFactor;
        var picked = new List<int>(limit);
        var pickedChunks = new HashSet<long>();
        while (picked.Count < limit && threshold >= floor - 1e-9)
        {
            foreach (var (index, score) in scored)
            {
                if (picked.Count >= limit || score < threshold || picked.Contains(index))
                {
                    continue;
                }

                if (pickedChunks.Add(candidateByIndex[index].ChunkId))
                {
                    picked.Add(index);
                }
            }

            if (factor <= 0 || factor >= 1)
            {
                break;
            }

            threshold *= factor;
        }

        return picked;
    }

    /// <summary>批量句向量化：按配置批量调用，返回与输入同序的向量；数量或维度不符时该批返回空向量。</summary>
    private async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedSentencesAsync(long userId, string modelKey,
        int dimension, string[] texts, CancellationToken ct)
    {
        var results = new List<ReadOnlyMemory<float>>(texts.Length);
        var batchSize = Math.Max(1, options.CurrentValue.Rag.EmbeddingBatchSize);
        for (var offset = 0; offset < texts.Length; offset += batchSize)
        {
            var batch = texts.Skip(offset).Take(batchSize).ToArray();
            var embedded = await embeddingClient.EmbedAsync(modelKey, batch,
                new AiUsageContext(userId, AiUsageScenes.Retrieval), ct);
            if (embedded.Vectors.Count != batch.Length)
            {
                return Enumerable.Repeat(ReadOnlyMemory<float>.Empty, texts.Length).ToList();
            }

            results.AddRange(embedded.Vectors);
        }

        return results;
    }

    /// <summary>余弦相似度；任一向量模长为 0 时返回 0。</summary>
    private static double Cosine(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        if (left.Length != right.Length || left.IsEmpty)
        {
            return 0;
        }

        var dot = 0d;
        var leftNorm = 0d;
        var rightNorm = 0d;
        for (var i = 0; i < left.Length; i++)
        {
            dot += left[i] * right[i];
            leftNorm += left[i] * left[i];
            rightNorm += right[i] * right[i];
        }

        var denominator = Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm);
        return denominator <= 0 ? 0 : dot / denominator;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "句级归因与模型显式引用冲突，保留显式引用（句起始 {SentenceStart}，显式 {ExplicitCount} 个，自动 {AutoCount} 个）")]
        public static partial void LogSentenceCitationConflict(ILogger logger, int sentenceStart, int explicitCount,
            int autoCount);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "句级归因完成：参与 {Sentences} 句，挂接 {Applied} 条候选引用")]
        public static partial void LogSentenceCitationApplied(ILogger logger, int sentences, int applied);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "句级引用归因失败，按原文进入引用绑定（注入 {Injected} 条）")]
        public static partial void LogSentenceAnnotationFailed(ILogger logger, Exception exception, int injected);
    }
}
