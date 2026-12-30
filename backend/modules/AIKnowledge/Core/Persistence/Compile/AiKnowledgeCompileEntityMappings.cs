using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence.Compile;

/// <summary>
/// 知识编译产物映射：结构树 / 页索引 / Wiki / 图谱实体 / 关系 / 本体断言 / 编译状态七张只读派生表。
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
            a.Property(p => p.TreeKind).Name("tree_kind").IsNullable(false)
                .StringLength(AiKnowledgeStructureNode.MaxTreeKindLength).Position(18);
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

        mappings.Map<AiKnowledgeEntity>("ai_knowledge_entity", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.Name).Name("name").IsNullable(false)
                .StringLength(AiKnowledgeEntity.MaxNameLength).Position(4);
            a.Property(p => p.NormalizedName).Name("normalized_name").IsNullable(false)
                .StringLength(AiKnowledgeEntity.MaxNormalizedNameLength).Position(5);
            a.Property(p => p.Type).Name("type").IsNullable(false)
                .StringLength(AiKnowledgeEntity.MaxTypeLength).Position(6);
            a.Property(p => p.AliasesJson).Name("aliases_json").IsNullable(true)
                .StringLength(-1).Position(7);
            a.Property(p => p.Description).Name("description").IsNullable(true)
                .StringLength(AiKnowledgeEntity.MaxDescriptionLength).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);
            a.Index("uk_ai_knowledge_entity_doc_norm_type", "knowledge_id,document_id,normalized_name,type", true);
            a.Index("idx_ai_knowledge_entity_knowledge", "knowledge_id");
        });

        mappings.Map<AiKnowledgeRelation>("ai_knowledge_relation", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.SourceEntityId).Name("source_entity_id").IsNullable(false).Position(4);
            a.Property(p => p.TargetEntityId).Name("target_entity_id").IsNullable(false).Position(5);
            a.Property(p => p.RelationType).Name("relation_type").IsNullable(false)
                .StringLength(AiKnowledgeRelation.MaxRelationTypeLength).Position(6);
            a.Property(p => p.Weight).Name("weight").IsNullable(false).Position(7);
            a.Property(p => p.EvidenceChunkIdsJson).Name("evidence_chunk_ids_json").IsNullable(true)
                .StringLength(-1).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);
            a.Index("uk_ai_knowledge_relation_edge",
                "knowledge_id,document_id,source_entity_id,target_entity_id,relation_type", true);
            a.Index("idx_ai_knowledge_relation_source", "knowledge_id,document_id,source_entity_id");
            a.Index("idx_ai_knowledge_relation_target", "knowledge_id,document_id,target_entity_id");
        });

        mappings.Map<AiKnowledgeOntologyAssertion>("ai_knowledge_ontology_assertion", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.Subject).Name("subject").IsNullable(false)
                .StringLength(AiKnowledgeOntologyAssertion.MaxSubjectLength).Position(4);
            a.Property(p => p.Predicate).Name("predicate").IsNullable(false)
                .StringLength(AiKnowledgeOntologyAssertion.MaxPredicateLength).Position(5);
            a.Property(p => p.ObjectValue).Name("object_value").IsNullable(false)
                .StringLength(AiKnowledgeOntologyAssertion.MaxObjectLength).Position(6);
            a.Property(p => p.EvidenceChunkIdsJson).Name("evidence_chunk_ids_json").IsNullable(true)
                .StringLength(-1).Position(7);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);
            a.Index("uk_ai_knowledge_assertion_triple",
                "knowledge_id,document_id,subject,predicate,object_value", true);
            a.Index("idx_ai_knowledge_assertion_knowledge", "knowledge_id");
        });

        mappings.Map<AiKnowledgeCompileState>("ai_knowledge_compile_state",
            ["DomainEvents", "HasArtifact"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(16).Position(4);
            a.Property(p => p.Stage).Name("stage").IsNullable(true)
                .StringLength(AiKnowledgeCompileState.MaxStageLength).Position(5);
            a.Property(p => p.ArtifactDigest).Name("artifact_digest").IsNullable(true)
                .StringLength(AiKnowledgeCompileState.MaxDigestLength).Position(6);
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
            a.Property(p => p.RequestedSeq).Name("requested_seq").IsNullable(false).Position(19);
            a.Property(p => p.StartedRunSeq).Name("started_run_seq").IsNullable(false).Position(20);
            a.Property(p => p.CompletedSeq).Name("completed_seq").IsNullable(false).Position(21);
            a.Property(p => p.RequestedForce).Name("requested_force").IsNullable(false).Position(22);
            a.Property(p => p.RunningForce).Name("running_force").IsNullable(false).Position(23);
            a.Property(p => p.Priority).Name("priority").IsNullable(false).Position(24);
            a.Property(p => p.TargetIndexGeneration).Name("target_index_generation").IsNullable(false).Position(25);
            a.Property(p => p.ArtifactIndexGeneration).Name("artifact_index_generation").IsNullable(false)
                .Position(26);
            a.Property(p => p.RunToken).Name("run_token").IsNullable(true)
                .StringLength(AiKnowledgeCompileState.MaxRunTokenLength).Position(27);
            a.Property(p => p.LeaseOwner).Name("lease_owner").IsNullable(true)
                .StringLength(AiKnowledgeCompileState.MaxLeaseOwnerLength).Position(28);
            a.Property(p => p.LeaseUntil).Name("lease_until").IsNullable(true).Position(29);
            a.Property(p => p.HeartbeatAtUtc).Name("heartbeat_at").IsNullable(true).Position(30);
            a.Property(p => p.NextRetryAtUtc).Name("next_retry_at").IsNullable(true).Position(31);
            a.Property(p => p.AttemptCount).Name("attempt_count").IsNullable(false).Position(32);
            a.Index("uk_ai_knowledge_compile_state_doc", "knowledge_id,document_id", true);
            a.Index("idx_ai_knowledge_compile_claim", "status,priority,next_retry_at");
            a.Index("idx_ai_knowledge_compile_lease", "status,lease_until");
        });

        mappings.Map<AiKnowledgeClaim>("ai_knowledge_claim", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.ChunkId).Name("chunk_id").IsNullable(false).Position(4);
            a.Property(p => p.Statement).Name("statement").IsNullable(false)
                .StringLength(AiKnowledgeClaim.MaxStatementLength).Position(5);
            a.Property(p => p.EvidenceQuote).Name("evidence_quote").IsNullable(true)
                .StringLength(AiKnowledgeClaim.MaxQuoteLength).Position(6);
            a.Property(p => p.QuoteStart).Name("quote_start").IsNullable(true).Position(7);
            a.Property(p => p.QuoteEnd).Name("quote_end").IsNullable(true).Position(8);
            a.Property(p => p.QuoteStatus).Name("quote_status").IsNullable(false)
                .StringLength(AiKnowledgeClaim.MaxQuoteStatusLength).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Index("idx_ai_knowledge_claim_chunk", "knowledge_id,document_id,chunk_id");
            a.Index("idx_ai_knowledge_claim_doc", "document_id");
            a.Index("idx_ai_knowledge_claim_knowledge", "knowledge_id");
        });

        mappings.Map<AiKnowledgeCompileLlmCache>("ai_knowledge_compile_llm_cache", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.CacheKey).Name("cache_key").IsNullable(false)
                .StringLength(AiKnowledgeCompileLlmCache.MaxCacheKeyLength).Position(2);
            a.Property(p => p.Kind).Name("kind").IsNullable(false)
                .StringLength(AiKnowledgeCompileLlmCache.MaxKindLength).Position(3);
            a.Property(p => p.ModelKey).Name("model_key").IsNullable(false)
                .StringLength(AiKnowledgeCompileLlmCache.MaxModelKeyLength).Position(4);
            a.Property(p => p.PromptVersion).Name("prompt_version").IsNullable(false)
                .StringLength(AiKnowledgeCompileLlmCache.MaxPromptVersionLength).Position(5);
            a.Property(p => p.ResponseJson).Name("response_json").IsNullable(false).StringLength(-1).Position(6);
            a.Property(p => p.InputTokens).Name("input_tokens").IsNullable(false).Position(7);
            a.Property(p => p.OutputTokens).Name("output_tokens").IsNullable(false).Position(8);
            a.Property(p => p.ExpiresAt).Name("expires_at").IsNullable(false).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(false).Position(10);
            a.Index("uk_compile_llm_cache_key", "cache_key", true);
            a.Index("idx_compile_llm_cache_expires", "expires_at");
        });
    }
}
