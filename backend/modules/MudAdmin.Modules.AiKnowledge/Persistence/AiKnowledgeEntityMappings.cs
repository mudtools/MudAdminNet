using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed class AiKnowledgeEntityMappings : IEntityMappingContributor
{
    public void Configure(IFreeSql fsql)
    {
        EntityMappings.Map<AiKnowledgeEntity>(fsql, "ai_knowledge", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(AiKnowledgeEntity.MaxNameLength).Position(2);
            a.Property(p => p.Description).Name("description").IsNullable(true).StringLength(AiKnowledgeEntity.MaxDescriptionLength).Position(3);
            a.Property(p => p.EmbeddingModelKey).Name("embedding_model_key").IsNullable(false).StringLength(AiKnowledgeEntity.MaxModelKeyLength).Position(4);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(5);
            a.Property(p => p.OwnerId).Name("owner_id").IsNullable(false).Position(6);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(12);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(13);
            a.Index("idx_ai_knowledge_status", "status");
        });

        EntityMappings.Map<AiKnowledgeDocument>(fsql, "ai_knowledge_document", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.SourceDocumentId).Name("source_document_id").IsNullable(false).Position(3);
            a.Property(p => p.OssId).Name("oss_id").IsNullable(false).Position(4);
            a.Property(p => p.FileName).Name("file_name").IsNullable(false).StringLength(AiKnowledgeDocument.MaxFileNameLength).Position(5);
            a.Property(p => p.ContentType).Name("content_type").IsNullable(true).StringLength(AiKnowledgeDocument.MaxContentTypeLength).Position(6);
            a.Property(p => p.FileSize).Name("file_size").IsNullable(false).Position(7);
            a.Property(p => p.OwnerId).Name("owner_id").IsNullable(false).Position(8);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(16).Position(9);
            a.Property(p => p.IndexGeneration).Name("index_generation").IsNullable(false).Position(10);
            a.Property(p => p.Attempts).Name("attempts").IsNullable(false).Position(11);
            a.Property(p => p.LeaseUntil).Name("lease_until").IsNullable(true).Position(12);
            a.Property(p => p.LastError).Name("last_error").IsNullable(true).StringLength(AiKnowledgeDocument.MaxErrorLength).Position(13);
            a.Property(p => p.ChunkCount).Name("chunk_count").IsNullable(false).Position(14);
            a.Property(p => p.IndexedAt).Name("indexed_at").IsNullable(true).Position(15);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(16);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(17);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(18);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(19);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(20);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(21);
            a.Index("idx_ai_knowledge_document_scan", "status,lease_until");
            a.Index("idx_ai_knowledge_document_knowledge", "knowledge_id");
            a.Index("uk_ai_knowledge_document_source", "source_document_id,knowledge_id", true);
        });

        EntityMappings.Map<AiKnowledgeChunk>(fsql, "ai_knowledge_chunk", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(2);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(3);
            a.Property(p => p.ChunkNo).Name("chunk_no").IsNullable(false).Position(4);
            a.Property(p => p.Content).Name("content").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.TokenCount).Name("token_count").IsNullable(false).Position(6);
            a.Property(p => p.Vector).Name("vector").IsNullable(false).StringLength(-1).Position(7);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(13);
            a.Index("uk_ai_knowledge_chunk_document_no", "document_id,chunk_no", true);
            a.Index("idx_ai_knowledge_chunk_knowledge", "knowledge_id,document_id");
        });
    }
}
