using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
/// 业务配置域实体映射（字典/参数/通知/消息/业务应用/敏感词规则）。列名/长度以源端 Schema 为准；主键均为应用侧雪花 ID（IsIdentity=false）。
/// </summary>
public sealed class SystemBusinessEntityMappings : FreeSqlEntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        // ── 业务敏感词规则 ───────────────────────────────────
        Map<SysSensitiveTermRule>(fsql, "sys_sensitive_term_rule", ["DomainEvents"], a =>
        {
            a.Property(p => p.RuleId).Name("rule_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Term).Name("term").IsNullable(false).StringLength(SysSensitiveTermRule.MaxTermLength).Position(2);
            a.Property(p => p.Alias).Name("alias").IsNullable(false).StringLength(SysSensitiveTermRule.MaxAliasLength).Position(3);
            a.Property(p => p.Enabled).Name("enabled").IsNullable(false).Position(4);
            a.Property(p => p.EffectiveFrom).Name("effective_from").IsNullable(true).Position(5);
            a.Property(p => p.EffectiveTo).Name("effective_to").IsNullable(true).Position(6);
            a.Property(p => p.ExemptRoleKeys).Name("exempt_role_keys").IsNullable(true)
                .StringLength(SysSensitiveTermRule.MaxExemptListLength).Position(7);
            a.Property(p => p.ExemptPerms).Name("exempt_perms").IsNullable(true)
                .StringLength(SysSensitiveTermRule.MaxExemptListLength).Position(8);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(15);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(16);
        });

        // ── 字典 ─────────────────────────────────────────────
        Map<SysDictType>(fsql, "sys_dict_type", ["DomainEvents"], a =>
        {
            a.Property(p => p.DictId).Name("dict_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DictName).Name("dict_name").IsNullable(true).StringLength(100).Position(2);
            a.Property(p => p.DictType).Name("dict_type").IsNullable(true).StringLength(100).Position(3);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(5);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(6);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(7);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(8);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(9);

            a.Index("idx_sys_dict_type_dict_type", "dict_type");
        });

        Map<SysDictData>(fsql, "sys_dict_data", ["DomainEvents"], a =>
        {
            a.Property(p => p.DictCode).Name("dict_code").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DictSort).Name("dict_sort").IsNullable(false).Position(2);
            a.Property(p => p.DictLabel).Name("dict_label").IsNullable(true).StringLength(100).Position(3);
            a.Property(p => p.DictValue).Name("dict_value").IsNullable(true).StringLength(100).Position(4);
            a.Property(p => p.DictType).Name("dict_type").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.CssClass).Name("css_class").IsNullable(true).StringLength(100).Position(6);
            a.Property(p => p.ListClass).Name("list_class").IsNullable(true).StringLength(100).Position(7);
            a.Property(p => p.IsDefault).Name("is_default").IsNullable(true).StringLength(1).Position(8);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);

            a.Index("idx_sys_dict_data_dict_type", "dict_type");
        });

        // ── 参数 ─────────────────────────────────────────────
        Map<SysConfig>(fsql, "sys_config", ["IsBuiltIn", "DomainEvents"], a =>
        {
            a.Property(p => p.ConfigId).Name("config_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ConfigName).Name("config_name").IsNullable(true).StringLength(100).Position(2);
            a.Property(p => p.ConfigKey).Name("config_key").IsNullable(true).StringLength(100).Position(3);
            a.Property(p => p.ConfigValue).Name("config_value").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.ConfigType).Name("config_type").IsNullable(true).StringLength(1).Position(5);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(6);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);

            a.Index("idx_sys_config_config_key", "config_key");
        });

        // ── 公告 ─────────────────────────────────────────────
        Map<SysNotice>(fsql, "sys_notice", ["DomainEvents"], a =>
        {
            a.Property(p => p.NoticeId).Name("notice_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.NoticeTitle).Name("notice_title").IsNullable(false).StringLength(50).Position(2);
            a.Property(p => p.NoticeType).Name("notice_type").IsNullable(false).StringLength(1).Position(3);
            a.Property(p => p.NoticeContent).Name("notice_content").IsNullable(true).StringLength(-1).Position(4);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(5);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(255).Position(6);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);
        });

        // ── 站内消息 ─────────────────────────────────────────
        Map<SysMessage>(fsql, "sys_message", ["DomainEvents"], a =>
        {
            a.Property(p => p.MessageId).Name("message_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Category).Name("category").IsNullable(false).StringLength(50).Position(2);
            a.Property(p => p.Type).Name("type").IsNullable(false).StringLength(50).Position(3);
            a.Property(p => p.Source).Name("source").IsNullable(false).StringLength(50).Position(4);
            a.Property(p => p.Title).Name("title").IsNullable(true).StringLength(200).Position(5);
            a.Property(p => p.Message).Name("message").IsNullable(true).StringLength(500).Position(6);
            a.Property(p => p.Content).Name("content").IsNullable(true).StringLength(-1).Position(7);
            a.Property(p => p.DataJson).Name("data_json").IsNullable(true).StringLength(-1).Position(8);
            a.Property(p => p.Path).Name("path").IsNullable(true).StringLength(500).Position(9);
            a.Property(p => p.SendUserIds).Name("send_user_ids").IsNullable(true).StringLength(2000).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);

            a.Index("idx_sys_message_category", "category");
            // 消息盒子按分类与时间窗口分页，未读数复用同一窗口索引。
            a.Index("idx_sys_message_category_time", "category,create_time");
        });

        // ── 用户消息已读（复合主键同时作为唯一键和已读查询索引）──────
        Map<SysMessageRead>(fsql, "sys_message_read", ["DomainEvents"], a =>
        {
            a.Property(p => p.UserId).Name("user_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.MessageId).Name("message_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(2);
            a.Property(p => p.ReadAt).Name("read_at").IsNullable(false).Position(3);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(4);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(5);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(6);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(7);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(8);
        });

        // ── 业务应用（目录 + 可见范围）────────────────────────────
        Map<SysBusinessApp>(fsql, "sys_business_app",
            ["Scopes", "IsPublished", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Code).Name("code").IsNullable(false).StringLength(64).Position(2);
            a.Property(p => p.Name).Name("name").IsNullable(false).StringLength(50).Position(3);
            a.Property(p => p.OwnerUserId).Name("owner_user_id").IsNullable(false).Position(4);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(16).Position(5);
            a.Property(p => p.Description).Name("description").IsNullable(true).StringLength(500).Position(6);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(7);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(8);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(9);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(10);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(11);
            a.Property(p => p.Version).Name("version").IsNullable(true).Position(12);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(13);

            a.Index("uk_sys_business_app_code", "code", true);
            a.Index("idx_sys_business_app_status", "status");
        });

        Map<SysBusinessAppScope>(fsql, "sys_business_app_scope", [], a =>
        {
            a.Property(p => p.BusinessAppId).Name("business_app_id").IsPrimary(true).IsIdentity(false)
                .IsNullable(false).Position(1);
            a.Property(p => p.ScopeType).Name("scope_type").IsPrimary(true).IsIdentity(false)
                .IsNullable(false).StringLength(16).Position(2);
            a.Property(p => p.ScopeId).Name("scope_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(3);

            a.Index("idx_sys_business_app_scope_target", "scope_type,scope_id");
        });

    }
}
