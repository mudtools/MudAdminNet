using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Compile;

/// <summary>
/// Claim 编译阶段协作者：按可见非空分段分批调用抽取端口，执行逐字证据门与限额。
/// 模型不可用、单批失败或解析失败只降级跳过并记警告与指标，绝不阻断其他编译产物。
/// </summary>
public sealed partial class AiKnowledgeClaimCompiler(
    IEnumerable<IAiKnowledgeClaimExtractor> extractors,
    ILogger<AiKnowledgeClaimCompiler> logger)
{
    public async Task<IReadOnlyList<AiKnowledgeClaim>> CompileAsync(long knowledgeId, long documentId,
        long ownerUserId, IReadOnlyList<AiKnowledgeCompileChunkView> chunks, bool claimsEnabled,
        AiRagCompileClaimOptions options, CancellationToken ct = default)
    {
        if (!claimsEnabled)
        {
            AiKnowledgeMetrics.OnClaimsCompile("skipped");
            return [];
        }

        var visibleChunks = chunks
            .Where(chunk => chunk.IsVisible && !string.IsNullOrWhiteSpace(chunk.Content))
            .OrderBy(chunk => chunk.ChunkNo)
            .ToList();
        if (visibleChunks.Count == 0)
        {
            AiKnowledgeMetrics.OnClaimsCompile("skipped");
            return [];
        }

        var extractor = extractors.FirstOrDefault();
        if (extractor is null)
        {
            AiKnowledgeMetrics.OnClaimsCompile("failed");
            Log.PortMissing(logger, documentId);
            return [];
        }

        var perChunkLimit = Math.Clamp(options.PerChunk <= 0 ? 12 : options.PerChunk, 1, 32);
        var maxPerDoc = Math.Clamp(options.MaxClaimsPerDoc <= 0 ? 300 : options.MaxClaimsPerDoc, 1, 2_000);
        var batchSize = Math.Clamp(options.BatchSize <= 0 ? 4 : options.BatchSize, 1, 16);
        var maxQuoteChars = Math.Clamp(options.MaxQuoteChars <= 0 ? 512 : options.MaxQuoteChars, 64, 1_024);
        var hardGate = string.Equals(options.EvidenceGate, AiRagCompileClaimOptions.EvidenceGateHard,
            StringComparison.OrdinalIgnoreCase);
        var gateTag = hardGate ? AiRagCompileClaimOptions.EvidenceGateHard : AiRagCompileClaimOptions.EvidenceGateSoft;

        var chunkById = visibleChunks.GroupBy(chunk => chunk.ChunkId).ToDictionary(group => group.Key, group => group.First());
        var perChunkCounts = new Dictionary<long, int>();
        var claims = new List<AiKnowledgeClaim>();
        var failedBatches = 0;
        var succeededBatches = 0;

        for (var offset = 0; offset < visibleChunks.Count && claims.Count < maxPerDoc; offset += batchSize)
        {
            ct.ThrowIfCancellationRequested();
            var batch = visibleChunks.Skip(offset).Take(batchSize).ToList();
            var request = new AiKnowledgeClaimExtractRequest(ownerUserId, knowledgeId, documentId,
                batch.Select(chunk => new AiKnowledgeClaimExtractChunk(chunk.ChunkId, chunk.Content, chunk.Heading)).ToArray(),
                perChunkLimit, maxQuoteChars);

            AiKnowledgeClaimExtractResult? result;
            try
            {
                result = await extractor.ExtractAsync(request, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                failedBatches++;
                Log.BatchException(logger, exception, documentId, offset / batchSize);
                continue;
            }

            if (result is not { Succeeded: true })
            {
                failedBatches++;
                Log.BatchFailed(logger, documentId, offset / batchSize, result?.Error ?? "抽取未成功");
                continue;
            }

            succeededBatches++;
            foreach (var item in result.Claims)
            {
                if (claims.Count >= maxPerDoc)
                {
                    break;
                }
                AddClaim(claims, perChunkCounts, chunkById, visibleChunks, knowledgeId, documentId, item,
                    perChunkLimit, maxQuoteChars, hardGate, gateTag);
            }
        }

        if (succeededBatches == 0)
        {
            AiKnowledgeMetrics.OnClaimsCompile("failed");
            Log.StageFailed(logger, documentId, failedBatches);
            return [];
        }

        AiKnowledgeMetrics.OnClaimsCompile("compiled");
        Log.StageCompiled(logger, documentId, claims.Count, failedBatches);
        return claims;
    }

    private static void AddClaim(List<AiKnowledgeClaim> claims, Dictionary<long, int> perChunkCounts,
        Dictionary<long, AiKnowledgeCompileChunkView> chunkById,
        IReadOnlyList<AiKnowledgeCompileChunkView> visibleChunks,
        long knowledgeId, long documentId, AiKnowledgeExtractedClaim item,
        int perChunkLimit, int maxQuoteChars, bool hardGate, string gateTag)
    {
        var statement = item.Statement?.Trim();
        if (string.IsNullOrWhiteSpace(statement))
        {
            return;
        }
        if (perChunkCounts.GetValueOrDefault(item.ChunkId) >= perChunkLimit)
        {
            return;
        }
        statement = statement.Length <= AiKnowledgeClaim.MaxStatementLength
            ? statement
            : statement[..AiKnowledgeClaim.MaxStatementLength];

        if (!chunkById.TryGetValue(item.ChunkId, out var chunk))
        {
            // 分块编号不在本批/本文档可见分段内：行本身无法锚定到合法分段，计证据拒绝并丢弃。
            AiKnowledgeMetrics.OnClaimsEvidenceRejected(gateTag, "chunk_not_found");
            return;
        }

        if (TryLocateEvidence(visibleChunks, chunk, item.Quote, maxQuoteChars, out var start, out var end, out var reason))
        {
            var slice = chunk.Content.Substring(start, end - start);
            if (slice.Length <= AiKnowledgeClaim.MaxQuoteLength)
            {
                claims.Add(AiKnowledgeClaim.Create(knowledgeId, documentId, chunk.ChunkId,
                    statement, slice, start, end, AiKnowledgeClaimQuoteStatus.Exact));
                perChunkCounts[chunk.ChunkId] = perChunkCounts.GetValueOrDefault(chunk.ChunkId) + 1;
                return;
            }
            reason = "quote_too_long";
        }

        AiKnowledgeMetrics.OnClaimsEvidenceRejected(gateTag, reason);
        if (hardGate)
        {
            return;
        }

        claims.Add(AiKnowledgeClaim.Create(knowledgeId, documentId, chunk.ChunkId,
            statement, null, null, null, AiKnowledgeClaimQuoteStatus.Unverified));
        perChunkCounts[chunk.ChunkId] = perChunkCounts.GetValueOrDefault(chunk.ChunkId) + 1;
    }

    private static bool TryLocateEvidence(IReadOnlyList<AiKnowledgeCompileChunkView> visibleChunks,
        AiKnowledgeCompileChunkView declaredChunk, string? quote, int maxQuoteChars,
        out int start, out int end, out string reason)
    {
        start = 0;
        end = 0;
        reason = "not_found";
        if (string.IsNullOrWhiteSpace(quote))
        {
            reason = "empty_quote";
            return false;
        }
        if (quote.Length > maxQuoteChars)
        {
            reason = "quote_too_long";
            return false;
        }
        if (AiClaimEvidenceGate.TryLocate(declaredChunk.Content, quote, out start, out end))
        {
            return true;
        }

        foreach (var other in visibleChunks)
        {
            if (other.ChunkId != declaredChunk.ChunkId
                && AiClaimEvidenceGate.TryLocate(other.Content, quote, out _, out _))
            {
                reason = "cross_chunk";
                return false;
            }
        }
        return false;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Claim 抽取端口未注册实现，本次编译跳过 Claim 阶段：documentId={DocumentId}")]
        public static partial void PortMissing(ILogger logger, long documentId);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Claim 抽取批次抛异常已降级跳过：documentId={DocumentId}, batchIndex={BatchIndex}")]
        public static partial void BatchException(ILogger logger, Exception exception, long documentId, int batchIndex);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Claim 抽取批次失败已降级跳过：documentId={DocumentId}, batchIndex={BatchIndex}, error={Error}")]
        public static partial void BatchFailed(ILogger logger, long documentId, int batchIndex, string error);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Claim 抽取全部批次失败，本阶段降级跳过：documentId={DocumentId}, failedBatches={FailedBatches}")]
        public static partial void StageFailed(ILogger logger, long documentId, int failedBatches);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "Claim 编译完成：documentId={DocumentId}, claims={Claims}, failedBatches={FailedBatches}")]
        public static partial void StageCompiled(ILogger logger, long documentId, int claims, int failedBatches);
    }
}
