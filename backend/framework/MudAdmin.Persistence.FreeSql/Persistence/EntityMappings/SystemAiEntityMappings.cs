using MudAdmin.Domain.AI;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
/// AI 域实体映射（模型/配额/用量/偏好/会话/工具授权与执行记录）。列名/长度以源端 Schema 为准；主键均为应用侧雪花 ID（IsIdentity=false）。
/// </summary>
public sealed class SystemAiEntityMappings : FreeSqlEntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        // ── AI 模型（运营层可热更清单；api_key 走 [EncryptField] 列加密）──
        Map<SysAiModel>(fsql, "sys_ai_model",
            ["IsEnabled", "IsDefaultModel", "SupportsToolCalls", "SupportsImageInput", "HasFallback",
             "CanUseStructuredOutput", "CanUseReasoning", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ModelKey).Name("model_key").IsNullable(false).StringLength(50).Position(2);
            a.Property(p => p.DisplayName).Name("display_name").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.Provider).Name("provider").IsNullable(true).StringLength(50).Position(4);
            a.Property(p => p.BaseUrl).Name("base_url").IsNullable(false).StringLength(255).Position(5);
            // 密文长度：AES + Base64 膨胀后仍要留余量（明文上限不在此列约束，业务侧限 500）
            a.Property(p => p.ApiKey).Name("api_key").IsNullable(true).StringLength(1000).Position(6);
            a.Property(p => p.ModelName).Name("model_name").IsNullable(false).StringLength(100).Position(7);
            a.Property(p => p.TimeoutSeconds).Name("timeout_seconds").IsNullable(false).Position(8);
            a.Property(p => p.MaxContextMessages).Name("max_context_messages").IsNullable(false).Position(9);
            a.Property(p => p.SystemPrompt).Name("system_prompt").IsNullable(true).StringLength(2000).Position(10);
            a.Property(p => p.SupportsTools).Name("supports_tools").IsNullable(false).StringLength(1).Position(11);
            a.Property(p => p.SupportsVision).Name("supports_vision").IsNullable(false).StringLength(1).Position(12);
            // 发布体检能力位（结构化输出/推理）：追加在末尾，避免重排既有 Position 影响已建表列序
            a.Property(p => p.SupportsStructuredOutput).Name("supports_structured_output").IsNullable(false).StringLength(1).Position(32);
            a.Property(p => p.SupportsReasoning).Name("supports_reasoning").IsNullable(false).StringLength(1).Position(33);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(13);
            a.Property(p => p.FallbackChainJson).Name("fallback_chain_json").IsNullable(true).StringLength(300)
                .Position(22);
            a.Property(p => p.DailyCallLimit).Name("daily_call_limit").IsNullable(false).Position(23);
            a.Property(p => p.DailyTokenLimit).Name("daily_token_limit").IsNullable(false).Position(31);
            a.Property(p => p.ContextWindowTokens).Name("context_window_tokens").IsNullable(false).Position(32);
            a.Property(p => p.ModelType).Name("model_type").IsNullable(false).StringLength(20).Position(24);
            a.Property(p => p.Temperature).Name("temperature").IsNullable(true).Position(25);
            a.Property(p => p.TopP).Name("top_p").IsNullable(true).Position(26);
            a.Property(p => p.MaxOutputTokens).Name("max_output_tokens").IsNullable(true).Position(27);
            a.Property(p => p.Dimension).Name("dimension").IsNullable(true).Position(28);
            // Embedding 资源位：词表资产 / 输入窗口 / 单批条数；追加在末尾，避免重排既有列序。
            a.Property(p => p.TokenizerAssetId).Name("tokenizer_asset_id").IsNullable(true)
                .StringLength(SysAiModel.MaxTokenizerAssetIdLength).Position(34);
            a.Property(p => p.MaxTokens).Name("max_tokens").IsNullable(true).Position(35);
            a.Property(p => p.BatchSize).Name("batch_size").IsNullable(true).Position(36);
            a.Property(p => p.ReasoningEffort).Name("reasoning_effort").IsNullable(true).StringLength(16).Position(29);
            a.Property(p => p.ReasoningOutput).Name("reasoning_output").IsNullable(true).StringLength(16).Position(30);
            a.Property(p => p.IsDefault).Name("is_default").IsNullable(false).StringLength(1).Position(14);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(15);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(16);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(17);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(18);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(19);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(20);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(21);

            // 唯一性由用例校验（逻辑删除后同一 key 仍需可重建，故不建唯一索引）
            a.Index("idx_sys_ai_model_model_key", "model_key");
            a.Index("idx_sys_ai_model_status", "status");
            a.Index("idx_sys_ai_model_type_default", "model_type,is_default");
        });

        // ── AI 额度策略（纯数值模板：名称 + 双上限；物理删除，删除前校验绑定引用）──
        Map<SysAiQuotaPolicy>(fsql, "sys_ai_quota_policy", ["HasAnyLimit", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false)
                .StringLength(SysAiQuotaPolicy.MaxNameLength).Position(2);
            a.Property(p => p.DailyCallLimit).Name("daily_call_limit").IsNullable(false).Position(3);
            a.Property(p => p.DailyTokenLimit).Name("daily_token_limit").IsNullable(false).Position(4);
            a.Property(p => p.Remark).Name("remark").IsNullable(true)
                .StringLength(SysAiQuotaPolicy.MaxRemarkLength).Position(5);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(6);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(7);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(8);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(9);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(10);

            // 策略名全局唯一（物理删除，同名可在删除后重建）
            a.Index("uk_sys_ai_quota_policy_name", "name", true);
        });

        // ── AI 额度绑定（主体 × 模型 → 策略；关系表语义，解绑即物理删除）──
        Map<SysAiQuotaAssignment>(fsql, "sys_ai_quota_assignment", ["IsGlobal", "IsWildcard", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.PolicyId).Name("policy_id").IsNullable(false).Position(2);
            a.Property(p => p.SubjectType).Name("subject_type").IsNullable(false)
                .StringLength(SysAiQuotaAssignment.MaxSubjectTypeLength).Position(3);
            // 全局默认主体固定 0，故 subject_id 不允许依赖 NULL 语义
            a.Property(p => p.SubjectId).Name("subject_id").IsNullable(false).Position(4);
            // 通配存空串而非 NULL：避免数据库 NULL 唯一索引歧义，也统一读取谓词
            a.Property(p => p.ModelKey).Name("model_key").IsNullable(false)
                .StringLength(SysAiQuotaAssignment.MaxModelKeyLength).Position(5);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(6);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(7);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(8);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(9);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(10);

            // 同一主体同一模型只能有一条绑定（具体与通配并存由 model_key 区分）
            a.Index("uk_sys_ai_quota_assignment_subject_model", "subject_type,subject_id,model_key", true);
            // 删除策略前按策略统计引用数
            a.Index("idx_sys_ai_quota_assignment_policy", "policy_id");
        });

        // ── AI 用量（追加型日志：一次请求一行；无 del_flag，统计与配额计数靠它）──
        Map<SysAiUsage>(fsql, "sys_ai_usage", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(2);
            // 调用时用户部门快照（后台任务为 null）：看板按部门聚合用，不回查用户当前部门
            a.Property(p => p.DeptId).Name("dept_id").IsNullable(true).Position(21);
            a.Property(p => p.ModelKey).Name("model_key").IsNullable(false).StringLength(50).Position(3);
            a.Property(p => p.ModelName).Name("model_name").IsNullable(true).StringLength(100).Position(4);
            a.Property(p => p.SessionId).Name("session_id").IsNullable(true).StringLength(64).Position(5);
            a.Property(p => p.ParentTurnId).Name("parent_turn_id").IsNullable(true).Position(17);
            a.Property(p => p.SubAgentId).Name("sub_agent_id").IsNullable(true).Position(18);
            a.Property(p => p.Depth).Name("depth").IsNullable(false).Position(19);
            // 有序降级链（如 m1→m2→m3）需要更长字段，单层来源装不下整条链
            a.Property(p => p.DegradedFrom).Name("degraded_from").IsNullable(true).StringLength(200).Position(6);
            // 场景维度可空：存量行无值，读侧按对话归并，避免自动加列时给老数据强加默认
            a.Property(p => p.Scene).Name("scene").IsNullable(true).StringLength(20).Position(20);
            a.Property(p => p.InputTokens).Name("input_tokens").IsNullable(false).Position(7);
            a.Property(p => p.OutputTokens).Name("output_tokens").IsNullable(false).Position(8);
            a.Property(p => p.DurationMs).Name("duration_ms").IsNullable(false).Position(9);
            a.Property(p => p.Success).Name("success").IsNullable(false).Position(10);
            // 列名带 is_ 前缀：stream 在部分方言里是保留字/易与函数名混淆
            a.Property(p => p.Stream).Name("is_stream").IsNullable(false).Position(11);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(12);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(13);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(14);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(15);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(16);

            // 配额判定：user_id + model_key + create_time（本地日界窗口内的次数）
            a.Index("idx_sys_ai_usage_user_model_time", "user_id,model_key,create_time");
            // 看板：按时间范围取数 + 按模型聚合
            a.Index("idx_sys_ai_usage_create_time", "create_time");
            // 看板：按部门聚合下钻（成本中心核算）
            a.Index("idx_sys_ai_usage_dept_time", "dept_id,create_time");
        });

        // ── AI 用户偏好（一人一行：上次选择的模型）──
        Map<SysAiUserPreference>(fsql, "sys_ai_user_pref", ["HasAttachmentConsent", "DomainEvents"], a =>
        {
            a.Property(p => p.UserId).Name("user_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DefaultModelKey).Name("default_model_key").IsNullable(true).StringLength(50).Position(2);
            a.Property(p => p.AttachmentConsentTime).Name("attachment_consent_time").IsNullable(true).Position(3);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(4);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(5);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(6);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(7);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(8);
        });

        // ── AI 会话（服务端历史唯一真相；逻辑删除，轮次物理删除）──
        Map<SysAiChatSession>(fsql, "sys_ai_chat_session", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(2);
            a.Property(p => p.SessionId).Name("session_id").IsNullable(false).StringLength(64).Position(3);
            a.Property(p => p.ModelKey).Name("model_key").IsNullable(false).StringLength(50).Position(4);
            a.Property(p => p.AgentId).Name("agent_id").IsNullable(true).Position(5);
            a.Property(p => p.AgentVersionId).Name("agent_version_id").IsNullable(true).Position(6);
            a.Property(p => p.Title).Name("title").IsNullable(false).StringLength(30).Position(7);
            a.Property(p => p.Summary).Name("summary").IsNullable(true).StringLength(-1).Position(8);
            a.Property(p => p.SummarySeq).Name("summary_seq").IsNullable(true).Position(9);
            a.Property(p => p.TurnCount).Name("turn_count").IsNullable(false).Position(10);
            a.Property(p => p.InputTokens).Name("input_tokens").IsNullable(false).Position(11);
            a.Property(p => p.OutputTokens).Name("output_tokens").IsNullable(false).Position(12);
            a.Property(p => p.LastMessageAt).Name("last_message_at").IsNullable(false).Position(13);
            a.Property(p => p.ContextGeneration).Name("context_generation").IsNullable(false).Position(14);
            a.Property(p => p.ScopeKind).Name("scope_kind").IsNullable(true).StringLength(16).Position(21);
            a.Property(p => p.ScopeId).Name("scope_id").IsNullable(true).Position(22);
            // 子智能体链路会话：只写不展示（会话列表过滤），不参与用户可见的会话统计
            a.Property(p => p.IsSubAgentThread).Name("is_sub_agent_thread").IsNullable(false).Position(23);
            // 自动运行会话：与子智能体同口径隐藏，但语义不同（前者是链路内部，后者是无人值守任务）
            a.Property(p => p.IsAutomatedRun).Name("is_automated_run").IsNullable(false).Position(24);
            a.Property(p => p.ContextBreakdownJson).Name("context_breakdown_json").IsNullable(true).StringLength(-1).Position(25);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(15);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(16);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(17);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(18);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(19);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(20);

            // 会话标识按用户唯一：同一 sessionId 不能被两个用户持有
            a.Index("uk_sys_ai_chat_session_user_session", "user_id,session_id", true);
            // 列表：按用户 + 最后消息时间倒序
            a.Index("idx_sys_ai_chat_session_user_time", "user_id,last_message_at");
            // 保留期清理：按最后消息时间扫描
            a.Index("idx_sys_ai_chat_session_last_message_at", "last_message_at");
            // 作用域：侧栏打标与按作用域统计（会话标识已是全局唯一键，作用域不参与唯一性）
            a.Index("idx_sys_ai_chat_session_user_scope", "user_id,scope_kind,scope_id,last_message_at");
        });

        // ── AI 会话轮次（user/assistant 各一行；物理删除，无 del_flag）──
        Map<SysAiChatTurn>(fsql, "sys_ai_chat_turn", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.SessionPk).Name("session_pk").IsNullable(false).Position(2);
            a.Property(p => p.Seq).Name("seq").IsNullable(false).Position(3);
            a.Property(p => p.Role).Name("role").IsNullable(false).StringLength(16).Position(4);
            a.Property(p => p.Content).Name("content").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.AttachmentsJson).Name("attachments_json").IsNullable(true).StringLength(-1).Position(6);
            a.Property(p => p.ModelKey).Name("model_key").IsNullable(true).StringLength(50).Position(7);
            // 与 sys_ai_usage.degraded_from 同宽：记录完整有序降级链
            a.Property(p => p.DegradedFrom).Name("degraded_from").IsNullable(true).StringLength(200).Position(8);
            a.Property(p => p.InputTokens).Name("input_tokens").IsNullable(false).Position(9);
            a.Property(p => p.OutputTokens).Name("output_tokens").IsNullable(false).Position(10);
            a.Property(p => p.DurationMs).Name("duration_ms").IsNullable(false).Position(11);
            a.Property(p => p.CitationsJson).Name("citations_json").IsNullable(true).StringLength(-1).Position(12);
            a.Property(p => p.CitationAuditJson).Name("citation_audit_json").IsNullable(true).StringLength(-1).Position(26);
            a.Property(p => p.ReasoningContent).Name("reasoning_content").IsNullable(true).StringLength(-1).Position(13);
            // 反馈列：仅助手行写入；组合索引支撑管理端按评级+时间筛选排序
            a.Property(p => p.FeedbackRating).Name("feedback_rating").IsNullable(true).StringLength(16).Position(20);
            a.Property(p => p.FeedbackReasonTagsJson).Name("feedback_reason_tags_json").IsNullable(true).StringLength(-1).Position(21);
            a.Property(p => p.FeedbackComment).Name("feedback_comment").IsNullable(true).StringLength(200).Position(22);
            a.Property(p => p.FeedbackTime).Name("feedback_time").IsNullable(true).Position(23);
            a.Property(p => p.ContextGeneration).Name("context_generation").IsNullable(false).Position(19);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(15);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(16);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(17);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(18);

            a.Index("uk_sys_ai_chat_turn_session_seq", "session_pk,seq", true);
            a.Index("idx_sys_ai_chat_turn_session_generation_seq", "session_pk,context_generation,seq");
            // 管理端反馈分析：按评级 + 反馈时间筛选排序
            a.Index("idx_sys_ai_chat_turn_feedback_rating_time", "feedback_rating,feedback_time");
        });

        // ── AI 工具授权（一行 = 工具授权键 × 角色；默认不授权）──
        Map<SysAiToolGrant>(fsql, "sys_ai_tool_authorization", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ToolKey).Name("tool_key").IsNullable(false)
                .StringLength(SysAiToolGrant.ToolKeyMaxLength).Position(2);
            a.Property(p => p.RoleId).Name("role_id").IsNullable(false).Position(3);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(4);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(5);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(6);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(7);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(8);

            // 同一工具同一角色只能有一行（覆盖式保存的幂等前提）
            a.Index("uk_sys_ai_tool_authorization_tool_role", "tool_key,role_id", true);
            // 按角色反查：登录时计算可见工具集合
            a.Index("idx_sys_ai_tool_authorization_role", "role_id");
        });

        // ── AI 工具动作（提议 + 确认两阶段写工具的待确认提案）──
        Map<SysAiToolAction>(fsql, "sys_ai_tool_action", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.SessionId).Name("session_id").IsNullable(false)
                .StringLength(SysAiToolAction.SessionIdMaxLength).Position(2);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(3);
            a.Property(p => p.ToolKey).Name("tool_key").IsNullable(false)
                .StringLength(SysAiToolAction.ToolKeyMaxLength).Position(4);
            a.Property(p => p.PayloadJson).Name("payload_json").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.Status).Name("status").IsNullable(false)
                .StringLength(SysAiToolAction.StatusMaxLength).Position(6);
            a.Property(p => p.ExpireTime).Name("expire_time").IsNullable(false).Position(7);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);

            // 确认/取消按「用户 + 主键」定位，避免凭主键猜他人提案
            a.Index("idx_sys_ai_tool_action_user", "user_id,session_id");
            // 惰性过期扫描：按状态 + 有效期收敛
            a.Index("idx_sys_ai_tool_action_status_expire", "status,expire_time");
        });

        // ── AI 自动运行记录（触发与执行解耦：执行器落 Pending，Api 运行时轮询领取）──
        Map<SysAiAgentRun>(fsql, "sys_ai_agent_run", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RunKey).Name("run_key").IsNullable(false).StringLength(SysAiAgentRun.RunKeyMaxLength).Position(2);
            a.Property(p => p.JobId).Name("job_id").IsNullable(false).Position(3);
            a.Property(p => p.OwnerUserId).Name("owner_user_id").IsNullable(false).Position(4);
            a.Property(p => p.RunIdentity).Name("run_identity").IsNullable(false).StringLength(16).Position(5);
            a.Property(p => p.ExecutedUserId).Name("executed_user_id").IsNullable(false).Position(6);
            a.Property(p => p.SessionId).Name("session_id").IsNullable(false).StringLength(SysAiAgentRun.RunKeyMaxLength).Position(7);
            a.Property(p => p.AgentId).Name("agent_id").IsNullable(true).Position(8);
            a.Property(p => p.AgentVersionId).Name("agent_version_id").IsNullable(true).Position(9);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(SysAiAgentRun.StatusMaxLength).Position(10);
            a.Property(p => p.Attempts).Name("attempts").IsNullable(false).Position(11);
            a.Property(p => p.MaxTurns).Name("max_turns").IsNullable(false).Position(12);
            a.Property(p => p.UsedTurns).Name("used_turns").IsNullable(false).Position(13);
            a.Property(p => p.BudgetTokens).Name("budget_tokens").IsNullable(false).Position(14);
            a.Property(p => p.UsedTokens).Name("used_tokens").IsNullable(false).Position(15);
            a.Property(p => p.LeaseExpireAt).Name("lease_expire_at").IsNullable(true).Position(16);
            a.Property(p => p.StartedAt).Name("started_at").IsNullable(true).Position(17);
            a.Property(p => p.FinishedAt).Name("finished_at").IsNullable(true).Position(18);
            a.Property(p => p.ErrorCode).Name("error_code").IsNullable(true).StringLength(SysAiAgentRun.ErrorCodeMaxLength).Position(19);
            a.Property(p => p.ErrorMessage).Name("error_message").IsNullable(true).StringLength(SysAiAgentRun.ErrorMessageMaxLength).Position(20);
            a.Property(p => p.ResultSummary).Name("result_summary").IsNullable(true).StringLength(-1).Position(21);
            a.Property(p => p.DeliveryStatus).Name("delivery_status").IsNullable(false).StringLength(16).Position(22);
            a.Property(p => p.ToolCallsJson).Name("tool_calls_json").IsNullable(true).StringLength(-1).Position(28);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(23);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(24);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(25);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(26);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(27);

            // 幂等键：同一任务同一触发秒只允许一行，并发重复投递靠它归并
            a.Index("uk_ai_agent_run_run_key", "run_key", true);
            a.Index("idx_ai_agent_run_job_id", "job_id");
            // 领取扫描：按状态 + 租约到期时刻取待处理行
            a.Index("idx_ai_agent_run_status_lease", "status,lease_expire_at");
        });

        // ── Push 运行态（长任务/自动运行一轮的生命周期与信号；run_id 唯一）──
        Map<SysAiPushTurn>(fsql, "sys_ai_push_turn", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RunId).Name("run_id").IsNullable(false).Position(2);
            a.Property(p => p.SessionId).Name("session_id").IsNullable(false).StringLength(SysAiPushTurn.SessionIdMaxLength).Position(3);
            a.Property(p => p.TurnNo).Name("turn_no").IsNullable(false).Position(4);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(SysAiPushTurn.StatusMaxLength).Position(5);
            a.Property(p => p.PreemptPayloadJson).Name("preempt_payload_json").IsNullable(true).StringLength(-1).Position(6);
            a.Property(p => p.StopMode).Name("stop_mode").IsNullable(true).StringLength(SysAiPushTurn.StopModeMaxLength).Position(7);
            a.Property(p => p.LeaseExpireAt).Name("lease_expire_at").IsNullable(true).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);

            // 幂等键：同一运行只允许一行，并发登记靠它归并
            a.Index("uk_ai_push_turn_run_id", "run_id", true);
            // 回收扫描：按状态 + 租约到期时刻取超时行
            a.Index("idx_ai_push_turn_status_lease", "status,lease_expire_at");
            // 会话归属查询：按会话列出运行态
            a.Index("idx_ai_push_turn_session", "session_id,turn_no");
        });

        // ── Text2SQL 数据源（管理端配置；connection_secret 走 [EncryptField] 列加密）──
        Map<SysAiDataSource>(fsql, "sys_ai_data_source", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false)
                .StringLength(SysAiDataSource.MaxNameLength).Position(2);
            a.Property(p => p.Provider).Name("provider").IsNullable(false)
                .StringLength(SysAiDataSource.MaxProviderLength).Position(3);
            a.Property(p => p.ConnectionSecret).Name("connection_secret").IsNullable(true)
                .StringLength(SysAiDataSource.MaxConnectionSecretLength).Position(4);
            a.Property(p => p.ReadOnly).Name("readonly").IsNullable(false).Position(5);
            a.Property(p => p.Enabled).Name("enabled").IsNullable(false).Position(6);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);

            a.Index("idx_sys_ai_data_source_name", "name");
            a.Index("idx_sys_ai_data_source_enabled", "enabled");
        });

    }
}
