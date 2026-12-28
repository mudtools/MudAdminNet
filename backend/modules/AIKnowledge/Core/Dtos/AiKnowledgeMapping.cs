using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Dtos;

internal static class AiKnowledgeMapping
{
    public static AiKnowledgeDocumentVo ToDocumentVo(AiKnowledgeDocument entity) => new()
    {
        Id = entity.Id,
        Code = entity.Code,
        KnowledgeId = entity.KnowledgeId,
        OssId = entity.OssId,
        FileName = entity.FileName,
        ContentType = entity.ContentType,
        FileSize = entity.FileSize,
        SourceDocumentId = entity.SourceDocumentId,
        // 直传文档的原文归知识库自持，下载能力位恒为 true；导入文档由列表处理器按源文档授权回填，
        // 缺省 false 是 fail-closed（不因忘记回填而多开一个下载入口）。
        CanDownloadOriginal = entity.SourceDocumentId is null,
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
        EnhanceNote = entity.EnhanceNote,
        MetaFieldsJson = entity.MetaFieldsJson,
        OcrApplied = entity.OcrApplied,
        OcrPages = entity.OcrPages,
        UnreadablePages = entity.UnreadablePages,
        LowConfidencePages = entity.LowConfidencePages,
        OcrAverageConfidence = entity.OcrAverageConfidence,
        OcrFailureKind = entity.OcrFailureKind,
        OcrMode = entity.OcrMode,
        ParseProfile = entity.ParseProfile,
        RequestedParseProfile = entity.RequestedParseProfile,
        DegradedReasons = entity.DegradedReasons,
        LastRunId = entity.LastRunId,
        AttachIndexEnabled = entity.AttachIndexEnabled,
        ManualBoundariesJson = entity.ManualBoundariesJson,
        IndexStage = entity.IndexStage,
        IndexProgress = entity.IndexProgress,
        CancelRequested = entity.CancelRequested,
        // 能力位由列表处理器按快照存在性与编辑权限回填，缺省 false 是 fail-closed。
        CanProofread = false,
        ProofreadStatus = entity.ProofreadStatus,
        ProofreadSyncStatus = entity.ProofreadSyncStatus,
        ProofreadSyncError = entity.ProofreadSyncError,
        HasActiveProofread = false,
        Version = entity.Version,
        CreateTime = entity.CreateTime,
        UpdateTime = entity.UpdateTime
    };

    public static AiKnowledgeChunkPipelineVo ToPipelineVo(AiKnowledgeChunkPipeline entity) => new(
        entity.Id,
        entity.KnowledgeId,
        entity.Name,
        entity.Kind,
        entity.PipelineVersion,
        entity.PipelineHash,
        entity.Enabled,
        entity.TemplateSnapshotJson,
        entity.DslJson,
        entity.CreateTime,
        entity.UpdateTime);
}
