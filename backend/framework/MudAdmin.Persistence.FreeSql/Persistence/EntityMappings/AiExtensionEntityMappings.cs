using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
///新增 AI 实体的显式映射：会话压缩审计、子智能体引用关系、技能资产与版本、模型模板预设。
/// 与 EntityMappings.System.cs / AiAssetEntityMappings 解耦，程序集扫描时自动装配。
/// </summary>
public sealed partial class AiExtensionEntityMappings : FreeSqlEntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        // ── 会话压缩审计（追加写入；供会话详情时间线回溯）──
        Map<SysAiChatCompaction>(fsql, "sys_ai_chat_compaction", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.SessionId).Name("session_id").IsNullable(false).StringLength(64).Position(2);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(3);
            a.Property(p => p.ModelKey).Name("model_key").IsNullable(true).StringLength(50).Position(4);
            a.Property(p => p.AgentId).Name("agent_id").IsNullable(true).Position(5);
            a.Property(p => p.AgentVersionId).Name("agent_version_id").IsNullable(true).Position(6);
            a.Property(p => p.ThroughSeq).Name("through_seq").IsNullable(false).Position(7);
            a.Property(p => p.Summary).Name("summary").IsNullable(false).StringLength(-1).Position(8);
            a.Property(p => p.DroppedTurns).Name("dropped_turns").IsNullable(false).Position(9);
            a.Property(p => p.Source).Name("source").IsNullable(false).StringLength(16).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
            a.Index("idx_sys_ai_chat_compaction_session", "session_id,through_seq");
        });

        // ── 子智能体引用关系（复合主键即唯一约束；与快照 JSON 不重复存 ID）──
        Map<AgentSubAgentRef>(fsql, "ai_agent_sub_agent_ref", ["DomainEvents"], a =>
        {
            a.Property(p => p.AgentVersionId).Name("agent_version_id").IsPrimary(true).IsNullable(false).Position(1);
            a.Property(p => p.SubAgentId).Name("sub_agent_id").IsPrimary(true).IsNullable(false).Position(2);
            a.Index("idx_ai_agent_sub_agent_ref_sub", "sub_agent_id");
        });

        // ── 技能引用关系（复合主键即唯一约束；引用具体版本行 ID = 发布冻结）──
        Map<AgentSkillRef>(fsql, "ai_agent_skill_ref", ["DomainEvents"], a =>
        {
            a.Property(p => p.AgentVersionId).Name("agent_version_id").IsPrimary(true).IsNullable(false).Position(1);
            a.Property(p => p.SkillVersionId).Name("skill_version_id").IsPrimary(true).IsNullable(false).Position(2);
            a.Index("idx_ai_agent_skill_ref_skill", "skill_version_id");
        });

        // ── 技能资产（名称永久唯一；状态唯一状态位；删除为逻辑删除）──
        Map<SysAiSkill>(fsql, "sys_ai_skill", ["IsEnabled", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(SysAiSkill.MaxNameLength).Position(2);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(3);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(4);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(5);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(6);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(7);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(8);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.DeleteTime).Name("delete_time").IsNullable(true).Position(10);
            a.Index("uk_sys_ai_skill_name", "name", true);
            a.Index("idx_sys_ai_skill_status", "status");
        });

        // ── 技能版本快照（不可变；ZIP 字节在 OSS，正文与资源清单入表；逻辑删除 + 回收游标）──
        Map<SysAiSkillVersion>(fsql, "sys_ai_skill_version", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.SkillId).Name("skill_id").IsNullable(false).Position(2);
            a.Property(p => p.VersionNo).Name("version_no").IsNullable(false).Position(3);
            a.Property(p => p.Description).Name("description").IsNullable(false)
                .StringLength(SysAiSkillVersion.MaxDescriptionLength).Position(4);
            a.Property(p => p.SkillMd).Name("skill_md").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.ResourceManifestJson).Name("resource_manifest_json").IsNullable(true)
                .StringLength(-1).Position(6);
            a.Property(p => p.ZipOssId).Name("zip_oss_id").IsNullable(false).Position(7);
            a.Property(p => p.ZipSha256).Name("zip_sha256").IsNullable(false)
                .StringLength(SysAiSkillVersion.MaxSha256Length).Position(8);
            a.Property(p => p.ZipSizeBytes).Name("zip_size_bytes").IsNullable(false).Position(9);
            a.Property(p => p.Remark).Name("remark").IsNullable(true)
                .StringLength(SysAiSkillVersion.MaxRemarkLength).Position(10);
            a.Property(p => p.Source).Name("source").IsNullable(false).StringLength(16).Position(11);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(12);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(13);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(14);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(15);
            a.Property(p => p.DeleteTime).Name("delete_time").IsNullable(true).Position(16);
            a.Property(p => p.RecycleTime).Name("recycle_time").IsNullable(true).Position(17);
            a.Property(p => p.MetadataJson).Name("metadata_json").IsNullable(true)
                .StringLength(-1).Position(18);
            a.Index("uk_sys_ai_skill_version_no", "skill_id,version_no", true);
            a.Index("idx_sys_ai_skill_version_skill", "skill_id");
            a.Index("idx_sys_ai_skill_version_recycle", "del_flag,delete_time");
        });

        // ── 技能运行事件（追加写入；装载/裁剪在装配期，引导工具归因在对话期）──
        Map<SysAiSkillEvent>(fsql, "sys_ai_skill_event", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.SkillId).Name("skill_id").IsNullable(false).Position(2);
            a.Property(p => p.SkillVersionId).Name("skill_version_id").IsNullable(false).Position(3);
            a.Property(p => p.SessionId).Name("session_id").IsNullable(true)
                .StringLength(SysAiSkillEvent.MaxSessionIdLength).Position(4);
            a.Property(p => p.EventType).Name("event_type").IsNullable(false)
                .StringLength(SysAiSkillEvent.MaxEventTypeLength).Position(5);
            a.Property(p => p.ToolName).Name("tool_name").IsNullable(true)
                .StringLength(SysAiSkillEvent.MaxToolNameLength).Position(6);
            a.Property(p => p.Chars).Name("chars").IsNullable(true).Position(7);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);
            a.Index("idx_sys_ai_skill_event_skill_time", "skill_id,create_time");
            a.Index("idx_sys_ai_skill_event_version", "skill_version_id");
        });

        // ── 模型模板预设（模型页快速填充的后端真源）──
        Map<SysAiProviderModelPreset>(fsql, "sys_ai_provider_model_preset", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Provider).Name("provider").IsNullable(false).StringLength(SysAiProviderModelPreset.MaxProviderLength).Position(2);
            a.Property(p => p.ModelType).Name("model_type").IsNullable(false).StringLength(SysAiProviderModelPreset.MaxModelTypeLength).Position(3);
            a.Property(p => p.ModelName).Name("model_name").IsNullable(false).StringLength(SysAiProviderModelPreset.MaxModelNameLength).Position(4);
            a.Property(p => p.Dimension).Name("dimension").IsNullable(true).Position(5);
            a.Property(p => p.SupportsTools).Name("supports_tools").IsNullable(false).Position(6);
            a.Property(p => p.BaseUrl).Name("base_url").IsNullable(true).StringLength(SysAiProviderModelPreset.MaxBaseUrlLength).Position(7);
            a.Property(p => p.DocsUrl).Name("docs_url").IsNullable(true).StringLength(SysAiProviderModelPreset.MaxDocsUrlLength).Position(8);
            a.Property(p => p.Sort).Name("sort").IsNullable(false).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Index("uk_sys_ai_provider_model_preset_provider_model", "provider,model_name", true);
        });
    }
}
