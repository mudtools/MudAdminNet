-- ============================================================================
-- RuoYi.Net 新增权限点菜单种子（MySQL）
-- ----------------------------------------------------------------------------
-- 背景：docs/dotnet10-migration-plan.md §6.5「197 权限点比对」结论——
--       参与比对的 175 处 / 120 个权限码已 100% 覆盖；另有 2 个**新增端点**
--       带来的新权限码在源端不存在，需补按钮种子，否则切流后非超管角色无权限：
--         · system:notice:export   —— 公告导出（源 SysNoticeController 无导出端点）
--         · monitor:cache:remove   —— 缓存清理（源 CacheController 仅有 GET /monitor/cache）
--       monitor:job:* 四个权限点的种子见 menu_job.sql。
-- 原则：只新增 sys_menu 行，不改源端已有菜单/角色；超管全权限直通，无需 sys_role_menu 行。
-- 结构：按钮挂在源端既有菜单下（ID 取自 script/sql/ry_vue.sql）：
--         通知公告 1761400000000000107；缓存监控 1761400000000000113。
-- ID 段 1761400000000019000 起（与 menu_job.sql 的 1761400000000018000 段不冲突）；
--       每行 NOT EXISTS 幂等守卫，可重复执行。
-- ============================================================================

-- 1) 按钮：公告导出（挂在「通知公告」下，order_num=5）
INSERT INTO sys_menu
  (menu_id, menu_name, parent_id, order_num, path, component, is_frame, is_cache,
   menu_type, visible, status, perms, icon, active_menu, ext,
   create_dept, create_by, create_time, update_by, update_time, remark)
SELECT 1761400000000019000, '公告导出', 1761400000000000107, 5, '', '', '',
       'N', 'Y', 'F', '0', '0', 'system:notice:export', '#', '', '',
       1761000000000000103, 1761100000000000001, NOW(), NULL, NULL,
       'RuoYi.Net 新增端点权限（docs §6.5 权限点比对）'
WHERE NOT EXISTS (SELECT 1 FROM sys_menu WHERE menu_id = 1761400000000019000);

-- 2) 按钮：缓存清理（挂在「缓存监控」下，order_num=1；对应 clearCacheName/Key/All 三个端点）
INSERT INTO sys_menu
  (menu_id, menu_name, parent_id, order_num, path, component, is_frame, is_cache,
   menu_type, visible, status, perms, icon, active_menu, ext,
   create_dept, create_by, create_time, update_by, update_time, remark)
SELECT 1761400000000019001, '缓存清理', 1761400000000000113, 1, '', '', '',
       'N', 'Y', 'F', '0', '0', 'monitor:cache:remove', '#', '', '',
       1761000000000000103, 1761100000000000001, NOW(), NULL, NULL,
       'RuoYi.Net 新增端点权限（docs §6.5 权限点比对）'
WHERE NOT EXISTS (SELECT 1 FROM sys_menu WHERE menu_id = 1761400000000019001);
