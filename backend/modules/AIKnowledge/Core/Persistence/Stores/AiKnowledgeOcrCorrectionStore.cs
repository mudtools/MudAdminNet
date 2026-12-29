using FreeSql;

using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Stores;

public sealed class AiKnowledgeOcrCorrectionStore(IFreeSql fsql, IIdGenerator idGenerator)
    : IAiKnowledgeOcrCorrectionStore
{
    public async Task<AiKnowledgeOcrCorrection?> GetCorrectionAsync(long documentId, CancellationToken ct = default)
        => await fsql.Select<AiKnowledgeOcrCorrection>().Where(a => a.DocumentId == documentId).FirstAsync(ct);

    /// <inheritdoc />
    public async Task SaveCorrectionAsync(AiKnowledgeOcrCorrection correction, int? expectedVersion,
        CancellationToken ct = default)
    {
        var existing = await fsql.Select<AiKnowledgeOcrCorrection>()
            .Where(a => a.DocumentId == correction.DocumentId).FirstAsync(ct);
        if (existing is null)
        {
            if (expectedVersion is not null)
            {
                throw new ConcurrencyConflictException("校对稿不存在");
            }
            correction.Id = idGenerator.NextId();
            correction.Version = 1;
            await fsql.Insert(correction).ExecuteAffrowsAsync(ct);
            return;
        }

        var baseVersion = expectedVersion ?? existing.Version ?? 1;
        var affected = await fsql.Update<AiKnowledgeOcrCorrection>()
            .Set(a => new AiKnowledgeOcrCorrection
            {
                KnowledgeId = correction.KnowledgeId,
                SnapshotId = correction.SnapshotId,
                BaselineHash = correction.BaselineHash,
                SourceSha256 = correction.SourceSha256,
                IsActive = correction.IsActive,
                DraftJson = correction.DraftJson,
                PublishedJson = correction.PublishedJson,
                PublishedHash = correction.PublishedHash,
                ReviewedPages = correction.ReviewedPages,
                Version = baseVersion + 1
            })
            .Where(a => a.Id == existing.Id && a.Version == baseVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException("校对稿版本已变化");
        }
        correction.Id = existing.Id;
        correction.Version = baseVersion + 1;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AiKnowledgeOcrCorrection>> GetCorrectionsByDocumentIdsAsync(
        IReadOnlyCollection<long> documentIds, CancellationToken ct = default)
    {
        if (documentIds.Count == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeOcrCorrection>()
            .Where(a => documentIds.Contains(a.DocumentId)).ToListAsync(ct);
    }

    public async Task<int> DeleteCorrectionsByDocumentIdAsync(long documentId, CancellationToken ct = default)
        => await fsql.Delete<AiKnowledgeOcrCorrection>().Where(a => a.DocumentId == documentId)
            .ExecuteAffrowsAsync(ct);
}
