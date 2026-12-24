using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// 知识编译产物映射：结构树 / 页索引 / Wiki / 编译状态四张只读派生表。
/// 由持久化适配器扫描本程序集内的 <see cref="IEntityMappingContributor"/> 自动装配，无需手工注册。
/// </summary>
public sealed class AiKnowledgeCompileEntityMappings : IEntityMappingContributor
{
    public void Configure(IEntityMappingContext mappings)
    {
        mappings.Map<AiKnowledgeStructureNode>("ai_knowledge_structure_node", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.ParentId).Name("parent_id").IsNullable(true).Position(4);
            a.Property(p => p.NodeType).Name("node_type").IsNullable(false)
                .StringLength(AiKnowledgeStructureNode.MaxNodeTypeLength).Position(5);
            a.Property(p => p.Title).Name("title").IsNullable(false)
                .StringLength(AiKnowledgeStructureNode.MaxTitleLength).Position(6);
            a.Property(p => p.Level).Name("level").IsNullable(false).Position(7);
            a.Property(p => p.OrderNo).Name("order_no").IsNullable(false).Position(8);
            a.Property(p => p.Path).Name("path").IsNullable(false)
                .StringLength(AiKnowledgeStructureNode.MaxPathLength).Position(9);
            a.Property(p => p.PageNo).Name("page_no").IsNullable(true).Position(10);
            a.Property(p => p.ChunkRefsJson).Name("chunk_refs_json").IsNullable(true)
                .StringLength(-1).Position(11);
            a.Property(p => p.Summary).Name("summary").IsNullable(true)
                .StringLength(AiKnowledgeStructureNode.MaxSummaryLength).Position(12);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(13);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(14);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(15);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(16);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(17);
            a.Index("idx_ai_knowledge_structure_doc", "knowledge_id,document_id");
            a.Index("idx_ai_knowledge_structure_parent", "parent_id");
        });

        mappings.Map<AiKnowledgePageIndex>("ai_knowledge_page_index", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.PageNo).Name("page_no").IsNullable(false).Position(4);
            a.Property(p => p.Title).Name("title").IsNullable(false)
                .StringLength(AiKnowledgePageIndex.MaxTitleLength).Position(5);
            a.Property(p => p.Summary).Name("summary").IsNullable(true)
                .StringLength(AiKnowledgePageIndex.MaxSummaryLength).Position(6);
            a.Property(p => p.AnchorChunkIdsJson).Name("anchor_chunk_ids_json").IsNullable(true)
                .StringLength(-1).Position(7);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);
            a.Index("uk_ai_knowledge_page_index_doc_no", "document_id,page_no", true);
            a.Index("idx_ai_knowledge_page_index_knowledge", "knowledge_id");
        });

        mappings.Map<AiKnowledgeWiki>("ai_knowledge_wiki", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.Scope).Name("scope").IsNullable(false)
                .StringLength(AiKnowledgeWiki.MaxScopeLength).Position(4);
            a.Property(p => p.RefId).Name("ref_id").IsNullable(false).Position(5);
            a.Property(p => p.Title).Name("title").IsNullable(false)
                .StringLength(AiKnowledgeWiki.MaxTitleLength).Position(6);
            a.Property(p => p.Summary).Name("summary").IsNullable(true)
                .StringLength(AiKnowledgeWiki.MaxSummaryLength).Position(7);
            a.Property(p => p.KeywordsJson).Name("keywords_json").IsNullable(true)
                .StringLength(-1).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);
            a.Index("uk_ai_knowledge_wiki_scope_ref", "document_id,scope,ref_id", true);
            a.Index("idx_ai_knowledge_wiki_knowledge", "knowledge_id");
        });

        mappings.Map<AiKnowledgeCompileState>("ai_knowledge_compile_state", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.Stage).Name("stage").IsNullable(true)
                .StringLength(AiKnowledgeCompileState.MaxStageLength).Position(4);
            a.Property(p => p.Digest).Name("digest").IsNullable(true)
                .StringLength(AiKnowledgeCompileState.MaxDigestLength).Position(5);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(16).Position(6);
            a.Property(p => p.ErrorCode).Name("error_code").IsNullable(true)
                .StringLength(AiKnowledgeCompileState.MaxErrorCodeLength).Position(7);
            a.Property(p => p.ErrorMessage).Name("error_message").IsNullable(true)
                .StringLength(AiKnowledgeCompileState.MaxErrorMessageLength).Position(8);
            a.Property(p => p.ArtifactCountsJson).Name("artifact_counts_json").IsNullable(true)
                .StringLength(-1).Position(9);
            a.Property(p => p.StartedAtUtc).Name("started_at").IsNullable(true).Position(10);
            a.Property(p => p.FinishedAtUtc).Name("finished_at").IsNullable(true).Position(11);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(12);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(13);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(14);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(15);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(16);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(17);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(18);
            a.Index("uk_ai_knowledge_compile_state_doc", "knowledge_id,document_id", true);
        });
    }
}
