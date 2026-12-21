using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
/// AI 提示词/智能体/发布快照/知识引用的独立显式映射贡献者。
/// 与 EntityMappings.System.cs 的 SysAiModel 段解耦，程序集扫描时自动装配。
/// </summary>
public sealed partial class AiAssetEntityMappings : FreeSqlEntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        Map<SysAiPrompt>(fsql, "sys_ai_prompt", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.PromptKey).Name("prompt_key").IsNullable(false).StringLength(SysAiPrompt.MaxPromptKeyLength).Position(2);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(SysAiPrompt.MaxNameLength).Position(3);
            a.Property(p => p.Content).Name("content").IsNullable(false).StringLength(-1).Position(4);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(SysAiPrompt.MaxRemarkLength).Position(5);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(6);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(7);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(8);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(9);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(10);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(11);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(12);
            a.Index("uk_sys_ai_prompt_prompt_key", "prompt_key", true);
        });

        // ── 提示词版本历史（追加写入；不含 del_flag / update_*，历史行永不改写）──
        Map<SysAiPromptVersion>(fsql, "sys_ai_prompt_version", ["ContentLength", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.PromptId).Name("prompt_id").IsNullable(false).Position(2);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(3);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(SysAiPrompt.MaxNameLength).Position(4);
            a.Property(p => p.Content).Name("content").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(SysAiPrompt.MaxRemarkLength).Position(6);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(7);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(8);
            a.Index("uk_sys_ai_prompt_version_prompt_no", "prompt_id,version", true);
        });

        Map<SysAiAgent>(fsql, "sys_ai_agent", ["IsEnabled", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.AgentKey).Name("agent_key").IsNullable(false).StringLength(SysAiAgent.MaxAgentKeyLength).Position(2);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(SysAiAgent.MaxNameLength).Position(3);
            a.Property(p => p.Description).Name("description").IsNullable(true).StringLength(SysAiAgent.MaxDescriptionLength).Position(4);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(5);
            a.Property(p => p.Icon).Name("icon").IsNullable(true).StringLength(SysAiAgent.MaxIconLength).Position(15);
            a.Property(p => p.VisibleDomains).Name("visible_domains").IsNullable(false)
                .StringLength(SysAiAgent.MaxVisibleDomainsLength).Position(6);
            a.Property(p => p.IsBuiltIn).Name("is_built_in").IsNullable(false).Position(7);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(13);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(14);
            a.Index("uk_sys_ai_agent_agent_key", "agent_key", true);
            a.Index("idx_sys_ai_agent_status", "status");
        });

        Map<SysAiAgentVersion>(fsql, "sys_ai_agent_version", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.AgentId).Name("agent_id").IsNullable(false).Position(2);
            a.Property(p => p.VersionNo).Name("version_no").IsNullable(false).Position(3);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(16).Position(4);
            a.Property(p => p.ConfigJson).Name("config_json").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.ConfigHash).Name("config_hash").IsNullable(false).StringLength(64).Position(6);
            a.Property(p => p.PublishedAt).Name("published_at").IsNullable(true).Position(7);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(8);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(9);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(10);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(11);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(12);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(13);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(14);
            a.Index("uk_sys_ai_agent_version_agent_no", "agent_id,version_no", true);
            a.Index("idx_sys_ai_agent_version_status", "agent_id,status");
        });

        Map<AgentKnowledgeRef>(fsql, "ai_agent_knowledge_ref", ["DomainEvents"], a =>
        {
            a.Property(p => p.AgentVersionId).Name("agent_version_id").IsPrimary(true).IsNullable(false).Position(1);
            a.Property(p => p.KnowledgeId).Name("knowledge_id").IsPrimary(true).IsNullable(false).Position(2);
            a.Index("idx_ai_agent_knowledge_ref_knowledge", "knowledge_id");
        });

        // ── 用户长期记忆（按用户 + 智能体隔离；向量随行保存，过期只影响召回不物理删除）──
        Map<SysAiAgentMemory>(fsql, "sys_ai_agent_memory", ["IsEnabled", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(2);
            a.Property(p => p.AgentId).Name("agent_id").IsNullable(true).Position(3);
            a.Property(p => p.MemoryType).Name("memory_type").IsNullable(false).StringLength(16).Position(4);
            a.Property(p => p.Content).Name("content").IsNullable(false).StringLength(2000).Position(5);
            a.Property(p => p.Keywords).Name("keywords").IsNullable(true).StringLength(200).Position(6);
            a.Property(p => p.Importance).Name("importance").IsNullable(false).Position(7);
            a.Property(p => p.Embedding).Name("embedding").IsNullable(true).StringLength(-1).Position(8);
            a.Property(p => p.ExpireTime).Name("expire_time").IsNullable(true).Position(9);
            a.Property(p => p.HitCount).Name("hit_count").IsNullable(false).Position(18);
            a.Property(p => p.LastHitTime).Name("last_hit_time").IsNullable(true).Position(19);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(16);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(17);
            a.Index("idx_sys_ai_agent_memory_user_status", "user_id,status");
            a.Index("idx_sys_ai_agent_memory_expire_time", "expire_time");
        });

        ConfigureMcpAssets(fsql);
    }
}
