using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// AI 编排模块实体映射贡献者：运行态（sys_ai_workflow_run）、检查点、执行事件与智能体模板。
/// <para>
/// 列名/长度与数据模型约定一致；主键均为应用侧雪花 ID（IsIdentity=false），
/// 索引覆盖时间线查询（run_key / session_id / status+lease_expire_at / run_id,cursor / run_id,seq）。
/// </para>
/// </summary>
public sealed class AiOrchestrationEntityMappings : IEntityMappingContributor
{
    public void Configure(IEntityMappingContext mappings)
    {
        MapWorkflowRun(mappings);
        MapCheckpoint(mappings);
        MapExecutionEvent(mappings);
        MapAgentTemplate(mappings);
        MapEvalSet(mappings);
        MapEvalCase(mappings);
        MapEvalRun(mappings);
    }

    private static void MapWorkflowRun(IEntityMappingContext mappings)
    {
        // ── 编排运行态（交互 + 自动共用；状态迁移 CAS，终态不可逆）──
        mappings.Map<SysAiWorkflowRun>("sys_ai_workflow_run", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RunKey).Name("run_key").IsNullable(false)
                .StringLength(SysAiWorkflowRun.RunKeyMaxLength).Position(2);
            a.Property(p => p.Source).Name("source").IsNullable(false).StringLength(16).Position(3);
            a.Property(p => p.JobId).Name("job_id").IsNullable(true).Position(4);
            a.Property(p => p.SessionId).Name("session_id").IsNullable(true).StringLength(64).Position(5);
            a.Property(p => p.AgentId).Name("agent_id").IsNullable(false).Position(6);
            a.Property(p => p.AgentVersionId).Name("agent_version_id").IsNullable(false).Position(7);
            a.Property(p => p.OrchestrationMode).Name("orchestration_mode").IsNullable(false)
                .StringLength(SysAiWorkflowRun.OrchestrationModeMaxLength).Position(8);
            a.Property(p => p.WorkflowDslHash).Name("workflow_dsl_hash").IsNullable(false)
                .StringLength(SysAiWorkflowRun.HashMaxLength).Position(9);
            a.Property(p => p.WorkflowSchemaVersion).Name("workflow_schema_version").IsNullable(false).Position(10);
            a.Property(p => p.CompilerVersion).Name("compiler_version").IsNullable(false)
                .StringLength(SysAiWorkflowRun.HashMaxLength).Position(11);
            a.Property(p => p.Status).Name("status").IsNullable(false)
                .StringLength(SysAiWorkflowRun.StatusMaxLength).Position(12);
            a.Property(p => p.CurrentNodeId).Name("current_node_id").IsNullable(true)
                .StringLength(SysAiWorkflowRun.NodeIdMaxLength).Position(13);
            a.Property(p => p.CheckpointId).Name("checkpoint_id").IsNullable(true).Position(14);
            a.Property(p => p.ResumeFromRunId).Name("resume_from_run_id").IsNullable(true).Position(15);
            a.Property(p => p.FailedNodesJson).Name("failed_nodes_json").IsNullable(true)
                .StringLength(-1).Position(16);
            a.Property(p => p.UsedNodes).Name("used_nodes").IsNullable(false).Position(17);
            a.Property(p => p.BudgetNodes).Name("budget_nodes").IsNullable(false).Position(18);
            a.Property(p => p.BudgetTokens).Name("budget_tokens").IsNullable(false).Position(19);
            a.Property(p => p.UsedTokens).Name("used_tokens").IsNullable(false).Position(20);
            a.Property(p => p.StartedAt).Name("started_at").IsNullable(true).Position(21);
            a.Property(p => p.FinishedAt).Name("finished_at").IsNullable(true).Position(22);
            a.Property(p => p.LeaseExpireAt).Name("lease_expire_at").IsNullable(true).Position(23);
            a.Property(p => p.ErrorCode).Name("error_code").IsNullable(true)
                .StringLength(SysAiWorkflowRun.ErrorCodeMaxLength).Position(24);
            a.Property(p => p.ErrorMessage).Name("error_message").IsNullable(true)
                .StringLength(SysAiWorkflowRun.ErrorMessageMaxLength).Position(25);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(26);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(27);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(28);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(29);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(30);
            a.Property(p => p.ForkedFromCheckpointId).Name("forked_from_checkpoint_id").IsNullable(true)
                .Position(31);

            // 幂等键全局唯一：同一 RunKey 只允许一次运行记录（重复提交被数据库兜底拒绝）
            a.Index("uk_sys_ai_workflow_run_run_key", "run_key", true);
            // 回收扫描：待处理/运行中按租约过期时刻筛选
            a.Index("idx_sys_ai_workflow_run_lease", "status,lease_expire_at");
            // 会话时间线与「我的运行」查询
            a.Index("idx_sys_ai_workflow_run_session", "session_id,create_time");
            a.Index("idx_sys_ai_workflow_run_agent", "agent_id,create_time");
        });
    }

    private static void MapCheckpoint(IEntityMappingContext mappings)
    {
        // ── 图执行检查点（追加只读；节点完整成功后写一行）──
        mappings.Map<SysAiWorkflowCheckpoint>("sys_ai_workflow_checkpoint", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RunId).Name("run_id").IsNullable(false).Position(2);
            a.Property(p => p.NodeId).Name("node_id").IsNullable(false)
                .StringLength(SysAiWorkflowCheckpoint.NodeIdMaxLength).Position(3);
            a.Property(p => p.Cursor).Name("cursor").IsNullable(false).Position(4);
            a.Property(p => p.StateJson).Name("state_json").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.DslHash).Name("dsl_hash").IsNullable(false)
                .StringLength(SysAiWorkflowCheckpoint.HashMaxLength).Position(6);
            a.Property(p => p.WorkflowSchemaVersion).Name("workflow_schema_version").IsNullable(false).Position(7);
            a.Property(p => p.CompilerVersion).Name("compiler_version").IsNullable(false)
                .StringLength(SysAiWorkflowCheckpoint.HashMaxLength).Position(8);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);

            // 恢复时按游标取最新检查点；时间线按运行回看节点轨迹
            a.Index("idx_sys_ai_workflow_checkpoint_run_cursor", "run_id,cursor");
            a.Index("idx_sys_ai_workflow_checkpoint_run_node", "run_id,node_id");
        });
    }

    private static void MapExecutionEvent(IEntityMappingContext mappings)
    {
        // ── append-only 执行事件（逻辑时钟 seq 由存储分配，唯一约束兜底乱序）──
        mappings.Map<SysAiExecutionEvent>("sys_ai_execution_event", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RunId).Name("run_id").IsNullable(false).Position(2);
            a.Property(p => p.Seq).Name("seq").IsNullable(false).Position(3);
            a.Property(p => p.ParentEventId).Name("parent_event_id").IsNullable(true).Position(4);
            a.Property(p => p.EventType).Name("event_type").IsNullable(false)
                .StringLength(SysAiExecutionEvent.EventTypeMaxLength).Position(5);
            a.Property(p => p.NodeId).Name("node_id").IsNullable(true)
                .StringLength(SysAiExecutionEvent.NodeIdMaxLength).Position(6);
            a.Property(p => p.PayloadJson).Name("payload_json").IsNullable(false).StringLength(-1).Position(7);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(8);

            // 逻辑时钟在运行内唯一且单调：并发追加的乱序由唯一约束暴露而非静默错排
            a.Index("uk_sys_ai_execution_event_run_seq", "run_id,seq", true);
            a.Index("idx_sys_ai_execution_event_run_type", "run_id,event_type");
        });
    }

    private static void MapAgentTemplate(IEntityMappingContext mappings)
    {
        // ── 内置智能体模板（种子幂等同步；仅用于套用为草稿）──
        mappings.Map<SysAiAgentTemplate>("sys_ai_agent_template", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.TemplateKey).Name("template_key").IsNullable(false)
                .StringLength(SysAiAgentTemplate.TemplateKeyMaxLength).Position(2);
            a.Property(p => p.Name).Name("name").IsNullable(false)
                .StringLength(SysAiAgentTemplate.NameMaxLength).Position(3);
            a.Property(p => p.CanvasCategory).Name("canvas_category").IsNullable(false)
                .StringLength(SysAiAgentTemplate.CanvasCategoryMaxLength).Position(4);
            a.Property(p => p.Description).Name("description").IsNullable(true)
                .StringLength(SysAiAgentTemplate.DescriptionMaxLength).Position(5);
            a.Property(p => p.OrchestrationMode).Name("orchestration_mode").IsNullable(false).StringLength(16).Position(6);
            a.Property(p => p.DslJson).Name("dsl_json").IsNullable(true).StringLength(-1).Position(7);
            a.Property(p => p.ConfigJson).Name("config_json").IsNullable(false).StringLength(-1).Position(8);
            a.Property(p => p.Demo).Name("demo").IsNullable(false).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(15);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(16);

            // 模板键全局唯一（种子按 key 幂等匹配）
            a.Index("uk_sys_ai_agent_template_key", "template_key", true);
            a.Index("idx_sys_ai_agent_template_category", "canvas_category");
        });
    }

    private static void MapEvalSet(IEntityMappingContext mappings)
    {
        // ── 评测集（由生产轨迹转换的回归用例集合）──
        mappings.Map<SysAiEvalSet>("sys_ai_eval_set", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false)
                .StringLength(SysAiEvalSet.NameMaxLength).Position(2);
            a.Property(p => p.Description).Name("description").IsNullable(true)
                .StringLength(SysAiEvalSet.DescriptionMaxLength).Position(3);
            a.Property(p => p.OwnerUserId).Name("owner_user_id").IsNullable(true).Position(4);
            a.Property(p => p.AgentId).Name("agent_id").IsNullable(false).Position(5);
            a.Property(p => p.AgentVersionId).Name("agent_version_id").IsNullable(false).Position(6);
            a.Property(p => p.CasesCount).Name("cases_count").IsNullable(false).Position(7);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);

            // 「我的评测集」按归属人 + 创建时间倒序
            a.Index("idx_sys_ai_eval_set_owner", "owner_user_id,create_time");
            a.Index("idx_sys_ai_eval_set_agent", "agent_id,agent_version_id");
        });
    }

    private static void MapEvalCase(IEntityMappingContext mappings)
    {
        // ── 评测用例（追加语义；执行顺序按主键升序稳定）──
        mappings.Map<SysAiEvalCase>("sys_ai_eval_case", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.SetId).Name("set_id").IsNullable(false).Position(2);
            a.Property(p => p.Title).Name("title").IsNullable(false)
                .StringLength(SysAiEvalCase.TitleMaxLength).Position(3);
            a.Property(p => p.InputJson).Name("input_json").IsNullable(false).StringLength(-1).Position(4);
            a.Property(p => p.ExpectationJson).Name("expectation_json").IsNullable(false)
                .StringLength(-1).Position(5);
            a.Property(p => p.SourceRunId).Name("source_run_id").IsNullable(true).Position(6);
            a.Property(p => p.Threshold).Name("threshold").IsNullable(false).Position(7);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);

            a.Index("idx_sys_ai_eval_case_set", "set_id,id");
        });
    }

    private static void MapEvalRun(IEntityMappingContext mappings)
    {
        // ── 评测运行（状态迁移 CAS，终态不可逆）──
        mappings.Map<SysAiEvalRun>("sys_ai_eval_run", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.EvalSetId).Name("eval_set_id").IsNullable(false).Position(2);
            a.Property(p => p.StrategyLabel).Name("strategy_label").IsNullable(false)
                .StringLength(SysAiEvalRun.StrategyLabelMaxLength).Position(3);
            a.Property(p => p.StrategyJson).Name("strategy_json").IsNullable(false).StringLength(-1).Position(4);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(20).Position(5);
            a.Property(p => p.TotalCases).Name("total_cases").IsNullable(false).Position(6);
            a.Property(p => p.PassedCases).Name("passed_cases").IsNullable(false).Position(7);
            a.Property(p => p.AvgScore).Name("avg_score").IsNullable(false).Position(8);
            a.Property(p => p.ReportJson).Name("report_json").IsNullable(true).StringLength(-1).Position(9);
            a.Property(p => p.StartedAt).Name("started_at").IsNullable(true).Position(10);
            a.Property(p => p.FinishedAt).Name("finished_at").IsNullable(true).Position(11);
            a.Property(p => p.ErrorCode).Name("error_code").IsNullable(true)
                .StringLength(SysAiEvalRun.ErrorCodeMaxLength).Position(12);
            a.Property(p => p.ErrorMessage).Name("error_message").IsNullable(true)
                .StringLength(SysAiEvalRun.ErrorMessageMaxLength).Position(13);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(15);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(16);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(17);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(18);

            a.Index("idx_sys_ai_eval_run_set", "eval_set_id,create_time");
        });
    }
}
