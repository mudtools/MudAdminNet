using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Dtos;

internal static class AiKnowledgeMapping
{
    public static AiKnowledgeDocumentVo ToDocumentVo(AiKnowledgeDocument entity) => new()
    {
        Id = entity.Id,
        KnowledgeId = entity.KnowledgeId,
        OssId = entity.OssId,
        FileName = entity.FileName,
        ContentType = entity.ContentType,
        FileSize = entity.FileSize,
        SourceDocumentId = entity.SourceDocumentId,
        OwnerId = entity.OwnerId,
        Status = entity.Status,
        VectorSyncStatus = entity.VectorSyncStatus,
        VectorSyncError = entity.VectorSyncError,
        IndexGeneration = entity.IndexGeneration,
        Attempts = entity.Attempts,
        LeaseUntil = entity.LeaseUntil,
        LastError = entity.LastError,
        ChunkCount = entity.ChunkCount,
        IndexedAt = entity.IndexedAt,
        Version = entity.Version,
        CreateTime = entity.CreateTime,
        UpdateTime = entity.UpdateTime
    };
}
