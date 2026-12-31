using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.AiKnowledge.Domain;


namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// 知识库实体映射配置
/// </summary>
public sealed class AiKnowledgeEntityMappings : IEntityMappingContributor
{
    public void Configure(IEntityMappingContext mappings)
    {
        mappings.Map<AiKnowledgeBase>("ai_knowledge", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(AiKnowledgeBase.MaxNameLength).Position(2);
            a.Property(p => p.Description).Name("description").IsNullable(true).StringLength(AiKnowledgeBase.MaxDescriptionLength).Position(3);
            a.Property(p => p.EmbeddingModelKey).Name("embedding_model_key").IsNullable(false).StringLength(AiKnowledgeBase.MaxModelKeyLength).Position(4);
            // 知识库级分块数值覆盖；可空表示"沿用全局值"（不写默认值，避免把"未配置"和"配置成 0"混为一谈）。
            a.Property(p => p.ChunkTargetChars).Name("chunk_target_chars").IsNullable(true).Position(14);
            a.Property(p => p.ChunkOverlapChars).Name("chunk_overlap_chars").IsNullable(true).Position(15);
            // 库级重排模型：查询期策略，可空 = 不启用；变更不触发重建索引。
            a.Property(p => p.RerankModelKey).Name("rerank_model_key").IsNullable(true)
                .StringLength(AiKnowledgeBase.MaxModelKeyLength).Position(16);
            // 库级文档元数据 schema；NULL = 未声明，索引期不抽取元数据。
            a.Property(p => p.MetadataSchemaJson).Name("metadata_schema_json").IsNullable(true)
                .StringLength(-1).Position(17);
            // 库级分块预设与重叠口径；NULL = 沿用全局配置。
            a.Property(p => p.ChunkingPreset).Name("chunking_preset").IsNullable(true)
                .StringLength(32).Position(18);
            a.Property(p => p.ChunkOverlapPercent).Name("chunk_overlap_percent").IsNullable(true).Position(19);
            a.Property(p => p.AutoQuestions).Name("auto_questions").IsNullable(true).Position(20);
            // 业务编码（纯展示）：由系统内置编号规则生成，库内编码全局唯一。
            a.Property(p => p.Code).Name("code").IsNullable(false)
                .StringLength(AiKnowledgeBase.MaxCodeLength).Position(21);
            // 库级默认解析档位：只影响此后新上传文档与显式重置，不触发整库重索引。
            a.Property(p => p.DefaultOcrMode).Name("default_ocr_mode").IsNullable(false)
                .StringLength(16).Position(22);
            // 库级视觉模型：NULL = 取全局默认视觉模型；只影响 Vision 档的后续重跑。
            a.Property(p => p.VisualModelKey).Name("visual_model_key").IsNullable(true)
                .StringLength(AiKnowledgeBase.MaxModelKeyLength).Position(23);
            // 库级父子分块开关；NULL = 沿用全局配置。
            a.Property(p => p.ParentChild).Name("parent_child").IsNullable(true).Position(24);
            // 查询期加权融合口径；NULL = 沿用全局权重，纯向量开关 NULL = 按全局混合检索开关。
            a.Property(p => p.VectorSimilarityWeight).Name("vector_similarity_weight").IsNullable(true).Position(25);
            a.Property(p => p.VectorOnly).Name("vector_only").IsNullable(true).Position(26);
            // 库级 rank feature 开关；默认关闭，纯查询期策略。
            a.Property(p => p.RankFeatureEnabled).Name("rank_feature_enabled").IsNullable(false).Position(27);
            // 库级表格行粒度：NULL = 自动整表；变更改变分段结构，必须整库重建。
            a.Property(p => p.TableRowsPerChunk).Name("table_rows_per_chunk").IsNullable(true).Position(28);
            // 库级查询增强开关与扩展模型键；查询期策略，不进索引 digest。
            a.Property(p => p.QueryExpansionEnabled).Name("query_expansion_enabled").IsNullable(false).Position(29);
            a.Property(p => p.QueryExpansionModelKey).Name("query_expansion_model_key").IsNullable(true)
                .StringLength(AiKnowledgeBase.MaxModelKeyLength).Position(30);
            // 库级 Claim Filter 开关；NULL = 沿用全局默认，纯问答期策略。
            a.Property(p => p.ClaimFilterEnabled).Name("claim_filter_enabled").IsNullable(true).Position(31);
            // 上次全量重建时间（UTC）：仅诊断展示，不进索引 digest。
            a.Property(p => p.LastFullRebuildAt).Name("last_full_rebuild_at").IsNullable(true).Position(32);
            // 库级图谱/本体抽取开关；变更必须整库重编，编译期产物随分段一起替换。
            a.Property(p => p.GraphEnabled).Name("graph_enabled").IsNullable(true).Position(33);
            a.Property(p => p.OntologyEnabled).Name("ontology_enabled").IsNullable(true).Position(34);
            a.Property(p => p.ClaimsEnabled).Name("claims_enabled").IsNullable(true).Position(35);
            // 库级生效切块管线版本；NULL = 未绑定，沿用库级切块字段。
            a.Property(p => p.ActivePipelineVersionId).Name("active_pipeline_version_id").IsNullable(true).Position(36);
            // 库级编译总开关；NULL = 沿用全局 Ai:Rag:Compile:Enabled，变更必须整库重编。
            a.Property(p => p.CompileEnabled).Name("compile_enabled").IsNullable(true).Position(37);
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
            a.Index("idx_ai_knowledge_name", "name");
            a.Index("uk_ai_knowledge_code", "code", true);
        });

        mappings.Map<AiKnowledgeDocument>("ai_knowledge_document", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            // 直传文档落 NULL（不是 0 哨兵）：唯一索引在 NULL 语义下不会把同一知识库的多篇直传文档判成重复。
            a.Property(p => p.SourceDocumentId).Name("source_document_id").IsNullable(true).Position(3);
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
            a.Property(p => p.VectorSyncStatus).Name("vector_sync_status").IsNullable(false).StringLength(16).Position(22);
            a.Property(p => p.VectorSyncError).Name("vector_sync_error").IsNullable(true).StringLength(AiKnowledgeDocument.MaxErrorLength).Position(23);
            a.Property(p => p.PublishedTargetId).Name("published_target_id").IsNullable(true).Position(24);
            a.Property(p => p.EnhanceNote).Name("enhance_note").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxEnhanceNoteLength).Position(25);
            // 文档级元数据（JSON 对象）；只用于检索前过滤，不进入正文与向量。
            a.Property(p => p.MetaFieldsJson).Name("meta_fields_json").IsNullable(true)
                .StringLength(-1).Position(26);
            // 上次成功索引的 digest；命中时可复用上一代分段（跳过解析与 LLM 增强）。
            a.Property(p => p.IndexDigest).Name("index_digest").IsNullable(true)
                .StringLength(64).Position(27);
            // 逻辑删除标志：文档改为逻辑删除后保留审计行；全局过滤器（del_flag='0'）自动排除已删行。
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(28);
            // OCR 诊断：覆盖页/不可读页清单 + 本次是否由 OCR 产出文本；重处理时清空。
            a.Property(p => p.OcrApplied).Name("ocr_applied").IsNullable(false).Position(29);
            a.Property(p => p.OcrPages).Name("ocr_pages").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxPageListLength).Position(30);
            a.Property(p => p.UnreadablePages).Name("unreadable_pages").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxPageListLength).Position(31);
            // OCR/解析失败分类：仅失败时写入，运维台按此筛选；成功与重跑前清空。
            a.Property(p => p.OcrFailureKind).Name("ocr_failure_kind").IsNullable(true)
                .StringLength(32).Position(37);
            // OCR 质量闭环：平均置信度/低置信行数/低置信页清单/降级原因，供运维定位问题源。
            a.Property(p => p.OcrAverageConfidence).Name("ocr_average_confidence").IsNullable(true).Position(38);
            a.Property(p => p.LowConfidenceLines).Name("low_confidence_lines").IsNullable(false).Position(39);
            a.Property(p => p.LowConfidencePages).Name("low_confidence_pages").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxPageListLength).Position(40);
            a.Property(p => p.DegradedReasons).Name("degraded_reasons").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxDegradedReasonsLength).Position(41);
            // 运行标识：每次索引尝试分配，进度/失败/取消按它关联并作为租约外的第三重 fencing。
            a.Property(p => p.LastRunId).Name("last_run_id").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxRunIdLength).Position(42);
            // 解析档位（Basic/Enhanced）：随文档持久化，索引期据此解析页数/DPI/时长预算。
            a.Property(p => p.OcrMode).Name("ocr_mode").IsNullable(false).StringLength(16).Position(32);
            // 外部解析档实际生效值（local/mineru/docling）；外部失败回落写 local。
            a.Property(p => p.ParseProfile).Name("parse_profile").IsNullable(false)
                .StringLength(AiKnowledgeDocument.MaxParseProfileLength).Position(43);
            // 用户请求的解析档：索引期不被生效值覆盖，用于「请求 mineru、实际 local」这类降级的治理展示。
            a.Property(p => p.RequestedParseProfile).Name("requested_parse_profile").IsNullable(false)
                .StringLength(AiKnowledgeDocument.MaxParseProfileLength).Position(50);
            // 人工切块边界 JSON（manual 预设）；提交时结构校验，索引期与全文做坐标契约复验。
            a.Property(p => p.ManualBoundariesJson).Name("manual_boundaries_json").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxManualBoundariesLength).Position(51);
            // 邮件/Epub 附件是否参与索引；默认参与，关闭时只登记引用。
            a.Property(p => p.AttachIndexEnabled).Name("attach_index_enabled").IsNullable(false).Position(44);
            // 媒体元数据 JSON（附件 OSS 键/SHA256）；无附件或未启用时为 NULL。
            a.Property(p => p.MediaMetaJson).Name("media_meta_json").IsNullable(true)
                .StringLength(-1).Position(45);
            // OCR 人工校对冗余列：仅由校对链路读写，普通索引完成时不触碰。
            a.Property(p => p.ProofreadStatus).Name("proofread_status").IsNullable(false)
                .StringLength(16).Position(46);
            a.Property(p => p.ProofreadSyncStatus).Name("proofread_sync_status").IsNullable(false)
                .StringLength(16).Position(47);
            a.Property(p => p.ProofreadSyncError).Name("proofread_sync_error").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxErrorLength).Position(48);
            a.Property(p => p.ProofreadAppliedHash).Name("proofread_applied_hash").IsNullable(true)
                .StringLength(64).Position(49);
            // 业务编码（纯展示，全局唯一）：同一源文档导入多个知识库时各自独立取号。
            a.Property(p => p.Code).Name("code").IsNullable(false)
                .StringLength(AiKnowledgeDocument.MaxCodeLength).Position(33);
            // 索引阶段/进度：低频写入，仅用于前端展示与轮询，不参与状态机与租约语义。
            a.Property(p => p.IndexStage).Name("index_stage").IsNullable(false).Position(34);
            a.Property(p => p.IndexProgress).Name("index_progress").IsNullable(false).Position(35);
            // 用户取消标志：处理中置位，由索引器在批次边界收口为 Cancelled。
            a.Property(p => p.CancelRequested).Name("cancel_requested").IsNullable(false).Position(36);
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
            a.Index("uk_ai_knowledge_document_code", "code", true);
            // 跨库文档队列固定按更新时间倒序分页，避免全表扫描排序。
            a.Index("idx_ai_knowledge_document_updated", "update_time");
        });

        mappings.Map<AiKnowledgeChunk>("ai_knowledge_chunk", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(2);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(3);
            a.Property(p => p.ChunkNo).Name("chunk_no").IsNullable(false).Position(4);
            a.Property(p => p.IndexGeneration).Name("index_generation").IsNullable(false).Position(5);
            a.Property(p => p.VectorTargetId).Name("vector_target_id").IsNullable(true).Position(6);
            a.Property(p => p.Content).Name("content").IsNullable(false).StringLength(-1).Position(7);
            a.Property(p => p.PrefixText).Name("prefix_text").IsNullable(false).StringLength(AiKnowledgeChunk.MaxPrefixLength).Position(8);
            a.Property(p => p.TokenCount).Name("token_count").IsNullable(false).Position(9);
            a.Property(p => p.Vector).Name("vector").IsNullable(false).StringLength(-1).Position(10);
            // 向量状态与原因码：缺向量块保留正文，靠这两列表达缺向量事实与治理统计口径。
            a.Property(p => p.VectorStatus).Name("vector_status").IsNullable(false)
                .StringLength(AiKnowledgeChunkVectorStatus.MaxLength).Position(35);
            a.Property(p => p.VectorReasonCode).Name("vector_reason_code").IsNullable(true)
                .StringLength(AiKnowledgeVectorReasonCodes.MaxLength).Position(36);
            a.Property(p => p.VectorDimension).Name("vector_dimension").IsNullable(false).Position(37);
            a.Property(p => p.StartPosition).Name("start_position").IsNullable(false).Position(11);
            a.Property(p => p.EndPosition).Name("end_position").IsNullable(false).Position(12);
            a.Property(p => p.Heading).Name("heading").IsNullable(true).StringLength(512).Position(13);
            // 标题层级：编译期结构树还原“章—节—小节”用，可空（无版面结构时为 NULL）。
            a.Property(p => p.HeadingLevel).Name("heading_level").IsNullable(true).Position(33);
            a.Property(p => p.Page).Name("page").IsNullable(true).Position(14);
            // 页内坐标：块起始字符在页面中的位置，为原文页内高亮铺路；可空。
            a.Property(p => p.Top).Name("top").IsNullable(true).Position(25);
            a.Property(p => p.Left).Name("left").IsNullable(true).Position(26);
            // 索引期 LLM 增强字段：只进关键词召回通道，不参与 embedding 与坐标契约。
            a.Property(p => p.Keywords).Name("keywords").IsNullable(true)
                .StringLength(AiKnowledgeChunk.MaxKeywordsLength).Position(22);
            a.Property(p => p.Questions).Name("questions").IsNullable(true)
                .StringLength(-1).Position(23);
            // 语义来源：正文为空、靠区域视觉描述才成立的占位块标记来源，仅诊断用。
            a.Property(p => p.SemanticSource).Name("semantic_source").IsNullable(true)
                .StringLength(AiKnowledgeChunk.MaxSemanticSourceLength).Position(27);
            // 区域视觉描述原文：只供分段查看展示，不参与召回打分与坐标契约。
            a.Property(p => p.SemanticDescription).Name("semantic_description").IsNullable(true)
                .StringLength(AiKnowledgeChunk.MaxSemanticDescriptionLength).Position(28);
            // 块级摘要：进向量拼接与关键词通道，不作为可引用正文。
            a.Property(p => p.Summary).Name("summary").IsNullable(true)
                .StringLength(AiKnowledgeChunk.MaxSummaryLength).Position(29);
            // 分块来源：auto/manual/dsl；人工与 DSL 分块需要区分以便诊断与复现。
            a.Property(p => p.SourceKind).Name("source_kind").IsNullable(false)
                .StringLength(AiKnowledgeChunk.MaxSourceKindLength).Position(30);
            // 产出本代分块的 DSL 管线版本；内置切分为 NULL。
            a.Property(p => p.PipelineVersionId).Name("pipeline_version_id").IsNullable(true).Position(31);
            // 多模态媒体引用 JSON（页码/字符锚点/OSS 缩略图键）；无媒体为 NULL。
            a.Property(p => p.MediaRefsJson).Name("media_refs_json").IsNullable(true)
                .StringLength(-1).Position(32);
            // embedding 输入快照（title/fields/title_weight/tokenizer_asset_id/embedding_model_key/dimension）：
            // 换模型或改权重后据此精确判定需要重算的块。
            a.Property(p => p.EmbeddingInputJson).Name("embedding_input_json").IsNullable(true)
                .StringLength(-1).Position(34);
            // 块内容类别：坐标契约、占位治理与容量口径按它分支，与 source_kind 正交。
            a.Property(p => p.ContentKind).Name("content_kind").IsNullable(false)
                .StringLength(MudAdmin.Modules.AiKnowledge.Domain.ChunkContentKind.MaxLength).Position(38);
            // 父子隐藏父行：父行 is_visible=false，不参与召回与向量同步。
            a.Property(p => p.IsVisible).Name("is_visible").IsNullable(false).Position(24);
            a.Property(p => p.ParentKey).Name("parent_key").IsNullable(true)
                .StringLength(AiKnowledgeChunk.MaxParentKeyLength).Position(15);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(16);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(17);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(18);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(19);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(20);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(21);
            a.Index("uk_ai_knowledge_chunk_document_no", "document_id,chunk_no,index_generation", true);
            a.Index("idx_ai_knowledge_chunk_knowledge", "knowledge_id,document_id");
            a.Index("idx_ai_knowledge_chunk_target", "vector_target_id");
            a.Index("idx_ai_knowledge_chunk_parent_key", "parent_key");
            a.Index("idx_ai_knowledge_chunk_visible", "is_visible");
        });

        mappings.Map<AiKnowledgeVectorTarget>("ai_knowledge_vector_target", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(3);
            a.Property(p => p.IndexGeneration).Name("index_generation").IsNullable(false).Position(4);
            a.Property(p => p.Attempts).Name("attempts").IsNullable(false).Position(5);
            a.Property(p => p.Provider).Name("provider").IsNullable(false).StringLength(32).Position(6);
            a.Property(p => p.CollectionName).Name("collection_name").IsNullable(false).StringLength(255).Position(7);
            a.Property(p => p.Dimension).Name("dimension").IsNullable(false).Position(8);
            a.Property(p => p.EmbeddingModelKey).Name("embedding_model_key").IsNullable(false).StringLength(128).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Index("uk_ai_knowledge_vector_target", "document_id,index_generation,attempts", true);
            a.Index("idx_ai_knowledge_vector_target_knowledge", "knowledge_id,document_id");
        });

        mappings.Map<AiKnowledgeVectorOutbox>("ai_knowledge_vector_outbox", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.TargetId).Name("target_id").IsNullable(false).Position(2);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(3);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(4);
            a.Property(p => p.IndexGeneration).Name("index_generation").IsNullable(false).Position(5);
            a.Property(p => p.Attempts).Name("attempts").IsNullable(false).Position(6);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(16).Position(7);
            a.Property(p => p.OwnerId).Name("owner_id").IsNullable(true).StringLength(128).Position(8);
            a.Property(p => p.LeaseUntil).Name("lease_until").IsNullable(true).Position(9);
            a.Property(p => p.NextAttemptAt).Name("next_attempt_at").IsNullable(true).Position(10);
            a.Property(p => p.LastError).Name("last_error").IsNullable(true).StringLength(AiKnowledgeVectorOutbox.MaxErrorLength).Position(11);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(12);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(13);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(14);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(15);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(16);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(17);
            // 发布模式：校对增量行带任务主键，发布/失败分支据此分流。
            a.Property(p => p.PublishMode).Name("publish_mode").IsNullable(false)
                .StringLength(16).Position(18);
            a.Property(p => p.ProofreadTaskId).Name("proofread_task_id").IsNullable(true).Position(19);
            a.Index("uk_ai_knowledge_vector_outbox_target", "target_id", true);
            a.Index("idx_ai_knowledge_vector_outbox_scan", "status,lease_until,next_attempt_at");
        });

        mappings.Map<AiKnowledgeVectorDelete>("ai_knowledge_vector_delete", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DedupeKey).Name("dedupe_key").IsNullable(false).StringLength(255).Position(2);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(3);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(4);
            a.Property(p => p.IndexGeneration).Name("index_generation").IsNullable(false).Position(5);
            a.Property(p => p.Attempts).Name("attempts").IsNullable(false).Position(6);
            a.Property(p => p.Provider).Name("provider").IsNullable(false).StringLength(32).Position(7);
            a.Property(p => p.CollectionName).Name("collection_name").IsNullable(false).StringLength(255).Position(8);
            a.Property(p => p.Dimension).Name("dimension").IsNullable(false).Position(9);
            a.Property(p => p.EmbeddingModelKey).Name("embedding_model_key").IsNullable(false).StringLength(128).Position(10);
            a.Property(p => p.VectorIdsJson).Name("vector_ids_json").IsNullable(false).StringLength(-1).Position(11);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(16).Position(12);
            a.Property(p => p.OwnerId).Name("owner_id").IsNullable(true).StringLength(128).Position(13);
            a.Property(p => p.LeaseUntil).Name("lease_until").IsNullable(true).Position(14);
            a.Property(p => p.RetainUntil).Name("retain_until").IsNullable(false).Position(15);
            a.Property(p => p.LastCleanupAt).Name("last_cleanup_at").IsNullable(true).Position(16);
            a.Property(p => p.NextAttemptAt).Name("next_attempt_at").IsNullable(true).Position(17);
            a.Property(p => p.LastError).Name("last_error").IsNullable(true).StringLength(AiKnowledgeVectorDelete.MaxErrorLength).Position(18);
            a.Property(p => p.FailureCount).Name("failure_count").IsNullable(false).Position(19);
            a.Property(p => p.DeadLetteredAt).Name("dead_lettered_at").IsNullable(true).Position(20);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(21);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(22);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(23);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(24);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(25);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(26);
            a.Index("uk_ai_knowledge_vector_delete_dedupe", "dedupe_key", true);
            a.Index("idx_ai_knowledge_vector_delete_scan", "status,next_attempt_at,lease_until");
        });

        // OCR 人工校对三表：基线快照、校对稿、非阻断发布任务。
        mappings.Map<AiKnowledgeOcrSnapshot>("ai_knowledge_ocr_snapshot", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(2);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(3);
            a.Property(p => p.SourceOssId).Name("source_oss_id").IsNullable(false).Position(4);
            a.Property(p => p.SourceSha256).Name("source_sha256").IsNullable(false)
                .StringLength(AiKnowledgeOcrSnapshot.MaxHashLength).Position(5);
            a.Property(p => p.ParseProfile).Name("parse_profile").IsNullable(false)
                .StringLength(AiKnowledgeOcrSnapshot.MaxProfileLength).Position(6);
            a.Property(p => p.OcrMode).Name("ocr_mode").IsNullable(false).StringLength(16).Position(7);
            a.Property(p => p.ExtractionVersion).Name("extraction_version").IsNullable(false).Position(8);
            a.Property(p => p.OcrProfileDigest).Name("ocr_profile_digest").IsNullable(true)
                .StringLength(AiKnowledgeOcrSnapshot.MaxProfileDigestLength).Position(9);
            a.Property(p => p.PageCount).Name("page_count").IsNullable(false).Position(10);
            a.Property(p => p.LineCount).Name("line_count").IsNullable(false).Position(11);
            a.Property(p => p.BaselineHash).Name("baseline_hash").IsNullable(false)
                .StringLength(AiKnowledgeOcrSnapshot.MaxHashLength).Position(12);
            a.Property(p => p.PagesJson).Name("pages_json").IsNullable(false).StringLength(-1).Position(13);
            a.Property(p => p.GroupsJson).Name("groups_json").IsNullable(false).StringLength(-1).Position(14);
            a.Property(p => p.MediaRefsJson).Name("media_refs_json").IsNullable(true)
                .StringLength(-1).Position(15);
            a.Property(p => p.SectionPropsJson).Name("section_props_json").IsNullable(true)
                .StringLength(-1).Position(16);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(17);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(18);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(19);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(20);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(21);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(22);
            // 快照按代次留档：重跑覆盖上校对稿合并需要旧基线行文本，故 document_id 不再唯一。
            a.Index("idx_ai_ocr_snapshot_doc", "document_id");
            a.Index("idx_ai_ocr_snapshot_knowledge", "knowledge_id");
        });

        mappings.Map<AiKnowledgeOcrCorrection>("ai_knowledge_ocr_correction", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(2);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(3);
            a.Property(p => p.SnapshotId).Name("snapshot_id").IsNullable(false).Position(4);
            a.Property(p => p.BaselineHash).Name("baseline_hash").IsNullable(false)
                .StringLength(AiKnowledgeOcrCorrection.MaxHashLength).Position(5);
            a.Property(p => p.SourceSha256).Name("source_sha256").IsNullable(false)
                .StringLength(AiKnowledgeOcrCorrection.MaxHashLength).Position(6);
            a.Property(p => p.IsActive).Name("is_active").IsNullable(false).Position(7);
            a.Property(p => p.DraftJson).Name("draft_json").IsNullable(false).StringLength(-1).Position(8);
            a.Property(p => p.PublishedJson).Name("published_json").IsNullable(true).StringLength(-1).Position(9);
            a.Property(p => p.PublishedHash).Name("published_hash").IsNullable(true)
                .StringLength(AiKnowledgeOcrCorrection.MaxHashLength).Position(10);
            a.Property(p => p.ReviewedPages).Name("reviewed_pages").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxPageListLength).Position(11);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(12);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(13);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(14);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(15);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(16);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(17);
            a.Index("uk_ai_ocr_correction_doc", "document_id", true);
            a.Index("idx_ai_ocr_correction_knowledge", "knowledge_id");
        });

        mappings.Map<AiKnowledgeOcrPublishTask>("ai_knowledge_ocr_publish_task", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DocumentId).Name("document_id").IsNullable(false).Position(2);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(3);
            a.Property(p => p.CorrectionId).Name("correction_id").IsNullable(false).Position(4);
            a.Property(p => p.CorrectionVersion).Name("correction_version").IsNullable(false).Position(5);
            a.Property(p => p.Mode).Name("mode").IsNullable(false)
                .StringLength(AiKnowledgeOcrPublishTask.MaxModeLength).Position(6);
            a.Property(p => p.Status).Name("status").IsNullable(false)
                .StringLength(AiKnowledgeOcrPublishTask.MaxStatusLength).Position(7);
            a.Property(p => p.PayloadHash).Name("payload_hash").IsNullable(false)
                .StringLength(AiKnowledgeOcrSnapshot.MaxHashLength).Position(8);
            a.Property(p => p.PublishDigest).Name("publish_digest").IsNullable(true)
                .StringLength(AiKnowledgeOcrSnapshot.MaxHashLength).Position(9);
            a.Property(p => p.BaseTargetId).Name("base_target_id").IsNullable(true).Position(10);
            a.Property(p => p.TargetGeneration).Name("target_generation").IsNullable(false).Position(11);
            a.Property(p => p.SourceSha256).Name("source_sha256").IsNullable(false)
                .StringLength(AiKnowledgeOcrSnapshot.MaxHashLength).Position(12);
            a.Property(p => p.Attempts).Name("attempts").IsNullable(false).Position(13);
            a.Property(p => p.MaxAttempts).Name("max_attempts").IsNullable(false).Position(14);
            a.Property(p => p.LeaseUntil).Name("lease_until").IsNullable(true).Position(15);
            a.Property(p => p.LastRunId).Name("last_run_id").IsNullable(true)
                .StringLength(AiKnowledgeOcrPublishTask.MaxRunIdLength).Position(16);
            a.Property(p => p.LastError).Name("last_error").IsNullable(true)
                .StringLength(AiKnowledgeDocument.MaxErrorLength).Position(17);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(18);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(19);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(20);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(21);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(22);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(23);
            a.Index("idx_ai_ocr_publish_task_document", "document_id");
            a.Index("idx_ai_ocr_publish_task_scan", "status,update_time");
        });

        mappings.Map<AiKnowledgeChunkPipeline>("ai_knowledge_chunk_pipeline", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsNullable(false).Position(2);
            a.Property(p => p.Name).Name("name").IsNullable(false)
                .StringLength(AiKnowledgeChunkPipeline.MaxNameLength).Position(3);
            // 种类：template（既有预设固化）/ dsl（白名单算子序列）。
            a.Property(p => p.Kind).Name("kind").IsNullable(false).StringLength(16).Position(4);
            a.Property(p => p.TemplateSnapshotJson).Name("template_snapshot_json").IsNullable(true)
                .StringLength(-1).Position(5);
            a.Property(p => p.DslJson).Name("dsl_json").IsNullable(true)
                .StringLength(-1).Position(6);
            a.Property(p => p.PipelineVersion).Name("pipeline_version").IsNullable(false).Position(7);
            a.Property(p => p.Enabled).Name("enabled").IsNullable(false).Position(8);
            a.Property(p => p.PipelineHash).Name("pipeline_hash").IsNullable(false)
                .StringLength(AiKnowledgeChunkPipeline.MaxHashLength).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(15);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(16);
            // 同一库内版本号唯一；库级 active 绑定由 ai_knowledge.active_pipeline_version_id 表达。
            a.Index("uk_ai_knowledge_chunk_pipeline_version", "knowledge_id,pipeline_version", true);
            a.Index("idx_ai_knowledge_chunk_pipeline_knowledge", "knowledge_id");
        });
    }
}
