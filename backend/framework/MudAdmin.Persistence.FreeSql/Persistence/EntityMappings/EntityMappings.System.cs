using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
/// 系统模块（sys_*）实体映射。
/// 列名/长度以源端 MySQL Schema 为准；主键均为应用侧雪花 ID（IsIdentity=false）。
/// 审计列 create_dept/create_by/create_time/update_by/update_time 与逻辑删除列 del_flag
/// 在继承自 AuditableEntity/LogicalDeleteEntity 的实体上统一声明，位置排在业务列之后。
/// </summary>
public sealed class SystemEntityMappings : FreeSqlEntityMappingsContributor
{
    public override void Configure(IFreeSql fsql)
    {
        // ── 用户 ─────────────────────────────────────────────
        Map<SysUser>(fsql, "sys_user", ["IsDisabled", "DomainEvents"], a =>
        {
            a.Property(p => p.UserId).Name("user_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DeptId).Name("dept_id").IsNullable(true).Position(2);
            a.Property(p => p.ManagerId).Name("manager_id").IsNullable(true).Position(3);
            a.Property(p => p.UserName).Name("user_name").IsNullable(false).StringLength(30).Position(4);
            a.Property(p => p.NickName).Name("nick_name").IsNullable(false).StringLength(30).Position(5);
            a.Property(p => p.UserType).Name("user_type").IsNullable(true).StringLength(10).Position(6);
            a.Property(p => p.Email).Name("email").IsNullable(true).StringLength(50).Position(7);
            a.Property(p => p.PhoneNumber).Name("phone_number").IsNullable(true).StringLength(11).Position(8);
            a.Property(p => p.Gender).Name("gender").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.Avatar).Name("avatar").IsNullable(true).Position(10);
            a.Property(p => p.Password).Name("password").IsNullable(true).StringLength(100).Position(11);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(12);
            a.Property(p => p.LoginIp).Name("login_ip").IsNullable(true).StringLength(128).Position(13);
            a.Property(p => p.LoginDate).Name("login_date").IsNullable(true).Position(14);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(15);
            a.Property(p => p.EmployeeNo).Name("employee_no").IsNullable(true).StringLength(64).Position(16);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(17);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(18);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(19);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(20);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(21);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(22);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(23);

            a.Index("idx_sys_user_user_name", "user_name");
            a.Index("idx_sys_user_dept_id", "dept_id");
            a.Index("idx_sys_user_manager", "manager_id");
            a.Index("idx_sys_user_employee_no", "employee_no");
        });

        // ── 角色 ─────────────────────────────────────────────
        Map<SysRole>(fsql, "sys_role", ["IsSuperAdmin", "IsDisabled", "DomainEvents"], a =>
        {
            a.Property(p => p.RoleId).Name("role_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RoleName).Name("role_name").IsNullable(false).StringLength(30).Position(2);
            a.Property(p => p.RoleKey).Name("role_key").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.RoleSort).Name("role_sort").IsNullable(false).Position(4);
            a.Property(p => p.DataScope).Name("data_scope").IsNullable(true).StringLength(1).Position(5);
            a.Property(p => p.MenuCheckStrictly).Name("menu_check_strictly").IsNullable(true).Position(6);
            a.Property(p => p.DeptCheckStrictly).Name("dept_check_strictly").IsNullable(true).Position(7);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(8);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(9);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(11);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(12);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(13);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(14);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(15);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(16);

            a.Index("idx_sys_role_role_key", "role_key");
        });

        // ── 菜单 ─────────────────────────────────────────────
        Map<SysMenu>(fsql, "sys_menu",
            ["Children", "IsMenuFrame", "IsInnerLink", "IsParentView", "RouteName", "RouterPath", "ComponentInfo",
                "DomainEvents"], a =>
        {
            a.Property(p => p.MenuId).Name("menu_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.MenuName).Name("menu_name").IsNullable(false).StringLength(50).Position(2);
            a.Property(p => p.ParentId).Name("parent_id").IsNullable(false).Position(3);
            a.Property(p => p.OrderNum).Name("order_num").IsNullable(false).Position(4);
            a.Property(p => p.Path).Name("path").IsNullable(true).StringLength(200).Position(5);
            a.Property(p => p.Component).Name("component").IsNullable(true).StringLength(255).Position(6);
            // 源端列名为 query（路由参数），不是 query_param
            a.Property(p => p.QueryParam).Name("query").IsNullable(true).StringLength(255).Position(7);
            a.Property(p => p.IsFrame).Name("is_frame").IsNullable(true).StringLength(1).Position(8);
            a.Property(p => p.IsCache).Name("is_cache").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.MenuType).Name("menu_type").IsNullable(true).StringLength(1).Position(10);
            a.Property(p => p.Visible).Name("visible").IsNullable(true).StringLength(1).Position(11);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(12);
            a.Property(p => p.Perms).Name("perms").IsNullable(true).StringLength(100).Position(13);
            a.Property(p => p.Icon).Name("icon").IsNullable(true).StringLength(100).Position(14);
            a.Property(p => p.ActiveMenu).Name("active_menu").IsNullable(true).StringLength(200).Position(15);
            a.Property(p => p.Ext).Name("ext").IsNullable(true).StringLength(500).Position(16);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(17);
            a.Property(p => p.Domain).Name("domain").IsNullable(false).StringLength(10).Position(18);
            a.Property(p => p.BusinessAppId).Name("business_app_id").IsNullable(true).Position(19);
            a.Property(p => p.Mobile).Name("mobile").IsNullable(false).Position(20);
            a.Property(p => p.I18nKey).Name("i18n_key").IsNullable(true).StringLength(100).Position(26);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(21);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(22);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(23);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(24);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(25);

            a.Index("idx_sys_menu_parent_id", "parent_id");
            a.Index("idx_sys_menu_domain", "domain");
            a.Index("idx_sys_menu_business_app", "business_app_id");
        });

        // ── 部门 ─────────────────────────────────────────────
        Map<SysDept>(fsql, "sys_dept", ["IsDisabled", "DomainEvents"], a =>
        {
            a.Property(p => p.DeptId).Name("dept_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ParentId).Name("parent_id").IsNullable(false).Position(2);
            a.Property(p => p.Ancestors).Name("ancestors").IsNullable(true).StringLength(50).Position(3);
            a.Property(p => p.DeptName).Name("dept_name").IsNullable(false).StringLength(30).Position(4);
            a.Property(p => p.DeptCategory).Name("dept_category").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.OrderNum).Name("order_num").IsNullable(false).Position(6);
            a.Property(p => p.Leader).Name("leader").IsNullable(true).Position(7);
            a.Property(p => p.Phone).Name("phone").IsNullable(true).StringLength(11).Position(8);
            a.Property(p => p.Email).Name("email").IsNullable(true).StringLength(50).Position(9);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(16);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(17);

            a.Index("idx_sys_dept_parent_id", "parent_id");
        });

        // ── 岗位 ─────────────────────────────────────────────
        Map<SysPost>(fsql, "sys_post", ["IsDisabled", "DomainEvents"], a =>
        {
            a.Property(p => p.PostId).Name("post_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DeptId).Name("dept_id").IsNullable(false).Position(2);
            a.Property(p => p.PostCode).Name("post_code").IsNullable(false).StringLength(64).Position(3);
            a.Property(p => p.PostCategory).Name("post_category").IsNullable(true).StringLength(100).Position(4);
            a.Property(p => p.PostName).Name("post_name").IsNullable(false).StringLength(50).Position(5);
            a.Property(p => p.PostSort).Name("post_sort").IsNullable(false).Position(6);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(7);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(8);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(9);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(10);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(11);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(12);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(13);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(14);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(15);
        });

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

        // ── 用户设备 ───────────────────────────────────────
        Map<SysUserDevice>(fsql, "sys_user_device", ["DomainEvents"], a =>
        {
            a.Property(p => p.UserId).Name("user_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DeviceId).Name("device_id").IsPrimary(true).IsIdentity(false).IsNullable(false)
                .StringLength(128).Position(2);
            a.Property(p => p.ClientId).Name("client_id").IsNullable(false).StringLength(64).Position(3);
            a.Property(p => p.DeviceName).Name("device_name").IsNullable(true).StringLength(128).Position(4);
            a.Property(p => p.OsName).Name("os_name").IsNullable(true).StringLength(64).Position(5);
            a.Property(p => p.OsVersion).Name("os_version").IsNullable(true).StringLength(64).Position(6);
            a.Property(p => p.AppVersion).Name("app_version").IsNullable(true).StringLength(64).Position(7);
            a.Property(p => p.Platform).Name("platform").IsNullable(false).StringLength(20).Position(8);
            a.Property(p => p.PushToken).Name("push_token").IsNullable(false).StringLength(512).Position(9);
            a.Property(p => p.LastActiveAt).Name("last_active_at").IsNullable(false).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
        });

        // ── 关联表（复合主键）───────────────────────────────
        Map<SysUserRole>(fsql, "sys_user_role", [], a =>
        {
            a.Property(p => p.UserId).Name("user_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RoleId).Name("role_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(2);

            a.Index("idx_sys_user_role_role_id", "role_id");
        });

        Map<SysRoleMenu>(fsql, "sys_role_menu", [], a =>
        {
            a.Property(p => p.RoleId).Name("role_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.MenuId).Name("menu_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(2);
        });

        Map<SysRoleDept>(fsql, "sys_role_dept", [], a =>
        {
            a.Property(p => p.RoleId).Name("role_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DeptId).Name("dept_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(2);
        });

        Map<SysUserPost>(fsql, "sys_user_post", [], a =>
        {
            a.Property(p => p.UserId).Name("user_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.PostId).Name("post_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(2);
        });

        Map<SysUserDept>(fsql, "sys_user_dept", ["IsPrimaryDept"], a =>
        {
            a.Property(p => p.UserId).Name("user_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DeptId).Name("dept_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(2);
            a.Property(p => p.IsPrimary).Name("is_primary").IsNullable(false).StringLength(1).Position(3);

            a.Index("idx_sys_user_dept_dept_id", "dept_id");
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

        // ── AI 模型（运营层可热更清单；api_key 走 [EncryptField] 列加密）──
        Map<SysAiModel>(fsql, "sys_ai_model",
            ["IsEnabled", "IsDefaultModel", "SupportsToolCalls", "SupportsImageInput", "HasFallback", "DomainEvents"], a =>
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
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(13);
            a.Property(p => p.FallbackChainJson).Name("fallback_chain_json").IsNullable(true).StringLength(300)
                .Position(22);
            a.Property(p => p.DailyCallLimit).Name("daily_call_limit").IsNullable(false).Position(23);
            a.Property(p => p.DailyTokenLimit).Name("daily_token_limit").IsNullable(false).Position(31);
            a.Property(p => p.ModelType).Name("model_type").IsNullable(false).StringLength(20).Position(24);
            a.Property(p => p.Temperature).Name("temperature").IsNullable(true).Position(25);
            a.Property(p => p.TopP).Name("top_p").IsNullable(true).Position(26);
            a.Property(p => p.MaxOutputTokens).Name("max_output_tokens").IsNullable(true).Position(27);
            a.Property(p => p.Dimension).Name("dimension").IsNullable(true).Position(28);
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
            a.Property(p => p.ReasoningContent).Name("reasoning_content").IsNullable(true).StringLength(-1).Position(13);
            a.Property(p => p.ContextGeneration).Name("context_generation").IsNullable(false).Position(13);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(15);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(16);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(17);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(18);

            a.Index("uk_sys_ai_chat_turn_session_seq", "session_pk,seq", true);
            a.Index("idx_sys_ai_chat_turn_session_generation_seq", "session_pk,context_generation,seq");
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

        // ── 用户设备推送登记（复合主键）──────────────────────
        Map<SysUserDevice>(fsql, "sys_user_device", ["DomainEvents"], a =>
        {
            a.Property(p => p.UserId).Name("user_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.DeviceId).Name("device_id").IsPrimary(true).IsIdentity(false).IsNullable(false)
                .StringLength(128).Position(2);
            a.Property(p => p.ClientId).Name("client_id").IsNullable(false).StringLength(64).Position(3);
            a.Property(p => p.DeviceName).Name("device_name").IsNullable(true).StringLength(100).Position(4);
            a.Property(p => p.OsName).Name("os_name").IsNullable(true).StringLength(50).Position(5);
            a.Property(p => p.OsVersion).Name("os_version").IsNullable(true).StringLength(50).Position(6);
            a.Property(p => p.AppVersion).Name("app_version").IsNullable(true).StringLength(50).Position(7);
            a.Property(p => p.Platform).Name("platform").IsNullable(false).StringLength(20).Position(8);
            // 推送令牌需跨库兼容：SQL Server NVARCHAR 上限 4000 字符、Oracle NVARCHAR2 标准模式上限 2000 字符，
            // 统一取 2000（真实 APNs/FCM 令牌远小于该值；该列参与等值查询，故不能用 LOB）。
            a.Property(p => p.PushToken).Name("push_token").IsNullable(false).StringLength(2000).Position(9);
            a.Property(p => p.LastActiveAt).Name("last_active_at").IsNullable(false).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
        });

        // ── 操作日志（无审计基类）───────────────────────────
        Map<SysOperLog>(fsql, "sys_oper_log", [], a =>
        {
            a.Property(p => p.OperId).Name("oper_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.Title).Name("title").IsNullable(true).StringLength(50).Position(2);
            a.Property(p => p.BusinessType).Name("business_type").IsNullable(false).Position(3);
            a.Property(p => p.Method).Name("method").IsNullable(true).StringLength(200).Position(4);
            a.Property(p => p.RequestMethod).Name("request_method").IsNullable(true).StringLength(10).Position(5);
            a.Property(p => p.OperatorType).Name("operator_type").IsNullable(false).Position(6);
            a.Property(p => p.OperName).Name("oper_name").IsNullable(true).StringLength(50).Position(7);
            a.Property(p => p.UserId).Name("user_id").IsNullable(true).Position(8);
            a.Property(p => p.DeptId).Name("dept_id").IsNullable(true).Position(9);
            a.Property(p => p.DeptName).Name("dept_name").IsNullable(true).StringLength(50).Position(10);
            a.Property(p => p.ClientKey).Name("client_key").IsNullable(true).StringLength(64).Position(11);
            a.Property(p => p.DeviceType).Name("device_type").IsNullable(true).StringLength(32).Position(12);
            a.Property(p => p.Browser).Name("browser").IsNullable(true).StringLength(50).Position(13);
            a.Property(p => p.Os).Name("os").IsNullable(true).StringLength(50).Position(14);
            a.Property(p => p.OperUrl).Name("oper_url").IsNullable(true).StringLength(255).Position(15);
            a.Property(p => p.OperIp).Name("oper_ip").IsNullable(true).StringLength(128).Position(16);
            a.Property(p => p.OperLocation).Name("oper_location").IsNullable(true).StringLength(255).Position(17);
            a.Property(p => p.OperParam).Name("oper_param").IsNullable(true).StringLength(2000).Position(18);
            a.Property(p => p.JsonResult).Name("json_result").IsNullable(true).StringLength(2000).Position(19);
            a.Property(p => p.Status).Name("status").IsNullable(false).Position(20);
            a.Property(p => p.ErrorMsg).Name("error_msg").IsNullable(true).StringLength(2000).Position(21);
            a.Property(p => p.OperTime).Name("oper_time").IsNullable(true).Position(22);
            a.Property(p => p.CostTime).Name("cost_time").IsNullable(false).Position(23);
            a.Property(p => p.Action).Name("oper_action").IsNullable(true).StringLength(50).Position(24);
            a.Property(p => p.TargetType).Name("target_type").IsNullable(true).StringLength(50).Position(25);
            a.Property(p => p.TargetId).Name("target_id").IsNullable(true).StringLength(128).Position(26);
            a.Property(p => p.TraceId).Name("trace_id").IsNullable(true).StringLength(32).Position(27);

            a.Index("idx_sys_oper_log_oper_time", "oper_time");
            a.Index("idx_sys_oper_log_type_time", "business_type,oper_time");
            a.Index("idx_sys_oper_log_status_time", "status,oper_time");
            a.Index("idx_sys_oper_log_name_time", "oper_name,oper_time");
            a.Index("idx_sys_oper_log_trace", "trace_id");
        });

        // ── 登录日志（无审计基类）───────────────────────────
        Map<SysLoginInfo>(fsql, "sys_login_info", [], a =>
        {
            a.Property(p => p.InfoId).Name("info_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.UserName).Name("user_name").IsNullable(true).StringLength(50).Position(2);
            a.Property(p => p.ClientKey).Name("client_key").IsNullable(true).StringLength(64).Position(3);
            a.Property(p => p.DeviceType).Name("device_type").IsNullable(true).StringLength(32).Position(4);
            a.Property(p => p.Ipaddr).Name("ipaddr").IsNullable(true).StringLength(128).Position(5);
            a.Property(p => p.LoginLocation).Name("login_location").IsNullable(true).StringLength(255).Position(6);
            a.Property(p => p.Browser).Name("browser").IsNullable(true).StringLength(50).Position(7);
            a.Property(p => p.Os).Name("os").IsNullable(true).StringLength(50).Position(8);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.Msg).Name("msg").IsNullable(true).StringLength(255).Position(10);
            a.Property(p => p.LoginTime).Name("login_time").IsNullable(true).Position(11);

            a.Index("idx_sys_login_info_login_time", "login_time");
        });

        // ── 调度执行日志（无审计基类）─────────────────────────
        Map<SysJobLog>(fsql, "sys_job_log", [], a =>
        {
            a.Property(p => p.JobLogId).Name("job_log_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.JobName).Name("job_name").IsNullable(true).StringLength(64).Position(2);
            a.Property(p => p.JobGroup).Name("job_group").IsNullable(true).StringLength(64).Position(3);
            a.Property(p => p.ExecutorName).Name("executor_name").IsNullable(true).StringLength(128).Position(4);
            a.Property(p => p.JobParams).Name("job_params").IsNullable(true).StringLength(2000).Position(5);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(6);
            // 可空：已存在的开发库加列时不会因存量行缺值阻塞（统计/筛选按 COALESCE 视为 execution）
            a.Property(p => p.LogType).Name("log_type").IsNullable(true).StringLength(20).Position(12);
            a.Property(p => p.JobMessage).Name("job_message").IsNullable(true).StringLength(500).Position(7);
            a.Property(p => p.ExceptionInfo).Name("exception_info").IsNullable(true).StringLength(2000).Position(8);
            a.Property(p => p.StartTime).Name("start_time").IsNullable(true).Position(9);
            a.Property(p => p.StopTime).Name("stop_time").IsNullable(true).Position(10);
            a.Property(p => p.CostTime).Name("cost_time").IsNullable(false).Position(11);
            // misfire 结构化增强（GAP-3）：原因码 / 进程内累计次数 / 最近时间，执行日志行留空
            a.Property(p => p.MisfireReasonCode).Name("misfire_reason_code").IsNullable(true).StringLength(32).Position(13);
            a.Property(p => p.MisfireCount).Name("misfire_count").IsNullable(true).Position(14);
            a.Property(p => p.LastMisfireTime).Name("last_misfire_time").IsNullable(true).Position(15);

            a.Index("idx_sys_job_log_job_name", "job_name");
            a.Index("idx_sys_job_log_start_time", "start_time");
            // 调度中心执行历史的两个筛选维度（分组/执行器 + 时间）
            a.Index("idx_sys_job_log_group_time", "job_group,start_time");
            a.Index("idx_sys_job_log_executor_time", "executor_name,start_time");
            // 概览统计与日志类型筛选（时间窗口内只看真实执行）
            a.Index("idx_sys_job_log_type_time", "log_type,start_time");
        });

        // ── 自定义定时任务定义（docs/PRD/调度中心自定义定时任务方案.md）──
        Map<SysJob>(fsql, "sys_job", ["DomainEvents"], a =>
        {
            a.Property(p => p.JobId).Name("job_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.JobKey).Name("job_key").IsNullable(false).StringLength(64).Position(2);
            a.Property(p => p.JobName).Name("job_name").IsNullable(false).StringLength(64).Position(3);
            a.Property(p => p.ExecutorName).Name("executor_name").IsNullable(false).StringLength(128).Position(4);
            a.Property(p => p.JobGroup).Name("job_group").IsNullable(false).StringLength(64).Position(5);
            a.Property(p => p.Description).Name("description").IsNullable(true).StringLength(200).Position(6);
            a.Property(p => p.TriggerType).Name("trigger_type").IsNullable(false).StringLength(16).Position(7);
            a.Property(p => p.CronExpression).Name("cron_expression").IsNullable(true).StringLength(100).Position(8);
            a.Property(p => p.IntervalSeconds).Name("interval_seconds").IsNullable(true).Position(9);
            a.Property(p => p.JobParams).Name("job_params").IsNullable(true).StringLength(2000).Position(10);
            a.Property(p => p.MaxRetryTimes).Name("max_retry_times").IsNullable(true).Position(11);
            a.Property(p => p.RetryInterval).Name("retry_interval").IsNullable(true).Position(12);
            a.Property(p => p.Paused).Name("paused").IsNullable(false).Position(13);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(15);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(16);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(17);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(18);

            // 稳定标识与展示名全局唯一：JobKey 是 Quartz 身份，JobName 是列表/日志展示与重名校验依据
            a.Index("uk_sys_job_job_key", "job_key", true);
            a.Index("uk_sys_job_job_name", "job_name", true);
            a.Index("idx_sys_job_executor", "executor_name");
        });

        // ── 客户端 ───────────────────────────────────────────
        Map<SysClient>(fsql, "sys_client", ["IsDisabled", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ClientId).Name("client_id").IsNullable(true).StringLength(64).Position(2);
            a.Property(p => p.ClientKey).Name("client_key").IsNullable(true).StringLength(32).Position(3);
            a.Property(p => p.ClientSecret).Name("client_secret").IsNullable(true).StringLength(64).Position(4);
            a.Property(p => p.GrantType).Name("grant_type").IsNullable(true).StringLength(255).Position(5);
            a.Property(p => p.DeviceType).Name("device_type").IsNullable(true).StringLength(32).Position(6);
            a.Property(p => p.AccessPath).Name("access_path").IsNullable(true)
                .StringLength(SysClient.MaxAccessPathLength).Position(7);
            a.Property(p => p.IpWhitelist).Name("ip_whitelist").IsNullable(true).StringLength(500).Position(8);
            a.Property(p => p.ActiveTimeout).Name("active_timeout").IsNullable(true).Position(9);
            a.Property(p => p.Timeout).Name("timeout").IsNullable(true).Position(10);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(11);
            a.Property(p => p.Domain).Name("domain").IsNullable(false).StringLength(10).Position(12);
            a.Property(p => p.MinClientVersion).Name("min_client_version").IsNullable(true).StringLength(32).Position(13);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(14);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(15);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(16);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(17);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(18);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(19);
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

        // ── OSS 对象（无审计基类，审计列内联）───────────────
        // ── 代码生成：gen_table / gen_table_column ─────────────────────────
        Map<MudAdmin.Domain.Tool.GenTable>(fsql, "gen_table", ["Columns", "IsCrud", "PrimaryColumn", "DomainEvents"], a =>
        {
            a.Property(p => p.TableId).Name("table_id").IsPrimary(true).IsIdentity(false).Position(1);
            a.Property(p => p.DataName).Name("data_name").IsNullable(true).StringLength(64).Position(2);
            a.Property(p => p.TableName).Name("table_name").IsNullable(false).StringLength(200).Position(3);
            a.Property(p => p.TableComment).Name("table_comment").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.ClassName).Name("class_name").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.TplCategory).Name("tpl_category").IsNullable(true).StringLength(200).Position(6);
            a.Property(p => p.FrontendType).Name("frontend_type").IsNullable(true).StringLength(20).Position(7);
            a.Property(p => p.PackageName).Name("package_name").IsNullable(true).StringLength(100).Position(8);
            a.Property(p => p.ModuleName).Name("module_name").IsNullable(true).StringLength(30).Position(9);
            a.Property(p => p.BusinessName).Name("business_name").IsNullable(true).StringLength(30).Position(10);
            a.Property(p => p.FunctionName).Name("function_name").IsNullable(true).StringLength(50).Position(11);
            a.Property(p => p.FunctionAuthor).Name("function_author").IsNullable(true).StringLength(50).Position(12);
            a.Property(p => p.GenType).Name("gen_type").IsNullable(true).StringLength(1).Position(13);
            a.Property(p => p.GenPath).Name("gen_path").IsNullable(true).StringLength(200).Position(14);
            a.Property(p => p.Options).Name("options").IsNullable(true).StringLength(1000).Position(15);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(21);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(16);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(17);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(18);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(19);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(20);
        });

        Map<MudAdmin.Domain.Tool.GenTableColumn>(fsql, "gen_table_column",
            ["IsPrimaryKey", "DomainEvents"], a =>
        {
            a.Property(p => p.ColumnId).Name("column_id").IsPrimary(true).IsIdentity(false).Position(1);
            a.Property(p => p.TableId).Name("table_id").IsNullable(true).Position(2);
            a.Property(p => p.ColumnName).Name("column_name").IsNullable(true).StringLength(200).Position(3);
            a.Property(p => p.ColumnComment).Name("column_comment").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.ColumnType).Name("column_type").IsNullable(true).StringLength(100).Position(5);
            a.Property(p => p.JavaType).Name("java_type").IsNullable(true).StringLength(500).Position(6);
            a.Property(p => p.JavaField).Name("java_field").IsNullable(true).StringLength(200).Position(7);
            a.Property(p => p.IsPk).Name("is_pk").IsNullable(true).StringLength(1).Position(8);
            a.Property(p => p.IsIncrement).Name("is_increment").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.IsRequired).Name("is_required").IsNullable(true).StringLength(1).Position(10);
            a.Property(p => p.IsInsert).Name("is_insert").IsNullable(true).StringLength(1).Position(11);
            a.Property(p => p.IsEdit).Name("is_edit").IsNullable(true).StringLength(1).Position(12);
            a.Property(p => p.IsList).Name("is_list").IsNullable(true).StringLength(1).Position(13);
            a.Property(p => p.IsQuery).Name("is_query").IsNullable(true).StringLength(1).Position(14);
            a.Property(p => p.QueryType).Name("query_type").IsNullable(true).StringLength(200).Position(15);
            a.Property(p => p.HtmlType).Name("html_type").IsNullable(true).StringLength(200).Position(16);
            a.Property(p => p.DictType).Name("dict_type").IsNullable(true).StringLength(200).Position(17);
            a.Property(p => p.Sort).Name("sort").IsNullable(true).Position(18);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(19);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(20);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(21);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(22);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(23);
        });

        Map<SysOss>(fsql, "sys_oss", [], a =>
        {
            a.Property(p => p.OssId).Name("oss_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.FileName).Name("file_name").IsNullable(false).StringLength(255).Position(2);
            a.Property(p => p.OriginalName).Name("original_name").IsNullable(false).StringLength(255).Position(3);
            a.Property(p => p.FileSuffix).Name("file_suffix").IsNullable(true).StringLength(10).Position(4);
            a.Property(p => p.Url).Name("url").IsNullable(true).StringLength(500).Position(5);
            a.Property(p => p.Service).Name("service").IsNullable(true).StringLength(20).Position(10);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(6);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(7);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(8);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(9);
        });

        // ── OSS 配置 ─────────────────────────────────────────
        Map<SysOssConfig>(fsql, "sys_oss_config", ["IsDefault", "DomainEvents"], a =>
        {
            a.Property(p => p.OssConfigId).Name("oss_config_id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.ConfigKey).Name("config_key").IsNullable(true).StringLength(50).Position(2);
            a.Property(p => p.AccessKey).Name("access_key").IsNullable(true).StringLength(255).Position(3);
            a.Property(p => p.SecretKey).Name("secret_key").IsNullable(true).StringLength(500).Position(4);
            a.Property(p => p.BucketName).Name("bucket_name").IsNullable(true).StringLength(255).Position(5);
            a.Property(p => p.Prefix).Name("prefix").IsNullable(true).StringLength(255).Position(6);
            a.Property(p => p.Domain).Name("domain").IsNullable(true).StringLength(255).Position(7);
            a.Property(p => p.Endpoint).Name("endpoint").IsNullable(true).StringLength(255).Position(8);
            a.Property(p => p.IsHttps).Name("is_https").IsNullable(true).StringLength(1).Position(9);
            a.Property(p => p.Region).Name("region").IsNullable(true).StringLength(255).Position(10);
            a.Property(p => p.AccessPolicy).Name("access_policy").IsNullable(true).StringLength(1).Position(11);
            a.Property(p => p.Status).Name("status").IsNullable(true).StringLength(1).Position(12);
            a.Property(p => p.Ext1).Name("ext1").IsNullable(true).StringLength(255).Position(13);
            a.Property(p => p.Ext2).Name("ext2").IsNullable(true).StringLength(255).Position(14);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(15);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(16);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(17);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(18);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(19);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(20);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(21);
        });

        // ── 社会化关系 ───────────────────────────────────────
        Map<SysSocial>(fsql, "sys_social", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.UserId).Name("user_id").IsNullable(false).Position(2);
            a.Property(p => p.AuthId).Name("auth_id").IsNullable(false).StringLength(255).Position(3);
            a.Property(p => p.Source).Name("source").IsNullable(false).StringLength(64).Position(4);
            a.Property(p => p.OpenId).Name("open_id").IsNullable(true).StringLength(255).Position(5);
            a.Property(p => p.UserName).Name("user_name").IsNullable(false).StringLength(50).Position(6);
            a.Property(p => p.NickName).Name("nick_name").IsNullable(true).StringLength(50).Position(7);
            a.Property(p => p.Email).Name("email").IsNullable(true).StringLength(50).Position(8);
            a.Property(p => p.Avatar).Name("avatar").IsNullable(true).StringLength(500).Position(9);
            a.Property(p => p.AccessToken).Name("access_token").IsNullable(false).StringLength(2000).Position(10);
            a.Property(p => p.ExpireIn).Name("expire_in").IsNullable(true).Position(11);
            a.Property(p => p.RefreshToken).Name("refresh_token").IsNullable(true).StringLength(2000).Position(12);
            a.Property(p => p.AccessCode).Name("access_code").IsNullable(true).StringLength(2000).Position(13);
            a.Property(p => p.UnionId).Name("union_id").IsNullable(true).StringLength(255).Position(14);
            a.Property(p => p.Scope).Name("scope").IsNullable(true).StringLength(500).Position(15);
            a.Property(p => p.TokenType).Name("token_type").IsNullable(true).StringLength(100).Position(16);
            a.Property(p => p.IdToken).Name("id_token").IsNullable(true).StringLength(2000).Position(17);
            a.Property(p => p.MacAlgorithm).Name("mac_algorithm").IsNullable(true).StringLength(100).Position(18);
            a.Property(p => p.MacKey).Name("mac_key").IsNullable(true).StringLength(500).Position(19);
            a.Property(p => p.Code).Name("code").IsNullable(true).StringLength(500).Position(20);
            a.Property(p => p.OauthToken).Name("oauth_token").IsNullable(true).StringLength(2000).Position(21);
            a.Property(p => p.OauthTokenSecret).Name("oauth_token_secret").IsNullable(true).StringLength(2000).Position(22);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(23);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(24);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(25);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(26);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(27);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(28);

            a.Index("idx_sys_social_user_id", "user_id");
            a.Index("idx_sys_social_auth_id", "auth_id");
        });

        // ── 单据编号规则 ─────────────────────────────────────
        Map<SysBillRule>(fsql, "sys_bill_rule", ["IsUnique", "IsDisabled", "Template", "DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RuleCode).Name("rule_code").IsNullable(false).StringLength(64).Position(2);
            a.Property(p => p.RuleName).Name("rule_name").IsNullable(false).StringLength(100).Position(3);
            a.Property(p => p.Category).Name("category").IsNullable(true).StringLength(64).Position(4);
            a.Property(p => p.SegmentsJson).Name("segments").IsNullable(false).StringLength(-1).Position(5);
            a.Property(p => p.UniqueFlag).Name("unique_flag").IsNullable(false).StringLength(1).Position(6);
            a.Property(p => p.TimeZone).Name("time_zone").IsNullable(true).StringLength(64).Position(7);
            a.Property(p => p.Status).Name("status").IsNullable(false).StringLength(1).Position(8);
            a.Property(p => p.Sort).Name("sort").IsNullable(false).Position(9);
            a.Property(p => p.Remark).Name("remark").IsNullable(true).StringLength(500).Position(10);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(11);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(12);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(13);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(14);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(15);
            a.Property(p => p.DelFlag).Name("del_flag").IsNullable(true).StringLength(1).Position(16);
            a.Property(p => p.Version).Name("version").IsNullable(false).Position(17);

            a.Index("idx_sys_bill_rule_status", "status");
        });

        // ── 单据编号计数器（物理删除，无逻辑删除列）──────────
        Map<SysBillRuleSequence>(fsql, "sys_bill_rule_sequence", ["DomainEvents"], a =>
        {
            a.Property(p => p.Id).Name("id").IsPrimary(true).IsIdentity(false).IsNullable(false).Position(1);
            a.Property(p => p.RuleId).Name("rule_id").IsNullable(false).Position(2);
            a.Property(p => p.CurrentValue).Name("current_value").IsNullable(false).Position(3);
            a.Property(p => p.CurrentPeriod).Name("current_period").IsNullable(false).StringLength(20).Position(4);
            a.Property(p => p.CreateDept).Name("create_dept").IsNullable(true).Position(5);
            a.Property(p => p.CreateBy).Name("create_by").IsNullable(true).Position(6);
            a.Property(p => p.CreateTime).Name("create_time").IsNullable(true).Position(7);
            a.Property(p => p.UpdateBy).Name("update_by").IsNullable(true).Position(8);
            a.Property(p => p.UpdateTime).Name("update_time").IsNullable(true).Position(9);
        });

        // ── 模块种子注册表（模块裁剪治理与版本报告）───────────
        Map<SysModuleSeed>(fsql, "sys_module_seed", [], a =>
        {
            a.Property(p => p.ModuleName).Name("module_name").IsPrimary(true).IsIdentity(false).IsNullable(false).StringLength(64).Position(1);
            a.Property(p => p.SeedVersion).Name("seed_version").IsNullable(false).StringLength(32).Position(2);
            a.Property(p => p.AppliedAt).Name("applied_at").IsNullable(false).Position(3);
            a.Property(p => p.Detail).Name("detail").IsNullable(true).StringLength(-1).Position(4);
            a.Property(p => p.Disabled).Name("disabled").IsNullable(false).Position(5);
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
    }
}
