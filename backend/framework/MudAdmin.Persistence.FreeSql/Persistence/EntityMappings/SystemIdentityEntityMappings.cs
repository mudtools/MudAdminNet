using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

/// <summary>
/// 身份与权限域实体映射（用户/角色/菜单/部门/岗位/客户端/社交绑定/设备）。列名/长度以源端 Schema 为准；主键均为应用侧雪花 ID（IsIdentity=false）。
/// </summary>
public sealed class SystemIdentityEntityMappings : FreeSqlEntityMappingsContributor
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

    }
}
