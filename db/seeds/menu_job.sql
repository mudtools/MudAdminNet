-- ============================================================================
-- RuoYi.Net 调度管理菜单权限种子（新增，不修改源端菜单）
-- ----------------------------------------------------------------------------
-- 背景：docs §5.7 / AGENTS.md——管理 API /monitor/job/* 为新增端点（源端无原生
--       job 页面），权限点自定义 monitor:job:list / trigger / pause / resume。
--       本种子仅新增 sys_menu 行，不动源端已有菜单/角色（sys_role_menu 由菜单
--       管理界面按需分配；超管 superadmin 全权限直通，无需授权行）。
-- 结构：在"系统监控"（menu_id=1761400000000000002）下新增 C 菜单「任务调度」+
--       4 个按钮权限，ID 段 1761400000000018000 起（源端最大 1761400000000001623，
--       无冲突）。
-- 可见性：C 菜单 visible='1'（隐藏）。plus-ui 尚无 monitor/job/index 页面，隐藏
--       避免破坏前端导航；前端落地该页面后改为 '0' 即可。
-- 兼容：列名与 RuoYi.Net SysMenu 映射一致（query 列名差异见 EntityMappings，
--       本种子显式列清单、不写该列，MySQL/SQLServer/PostgreSQL/Oracle 通用）；
--       每行带 NOT EXISTS 幂等守卫，可重复执行。
-- ============================================================================

-- 1) 目录/菜单：任务调度（挂在 系统监控=1761400000000000002 下，order_num=6）
INSERT INTO sys_menu
  (menu_id, menu_name, parent_id, order_num, path, component, is_frame, is_cache,
   menu_type, visible, status, perms, icon, active_menu, ext,
   create_dept, create_by, create_time, update_by, update_time, remark)
SELECT 1761400000000018000, '任务调度', 1761400000000000002, 6, 'job', 'monitor/job/index',
       'N', 'Y', 'C', '1', '0', 'monitor:job:list', 'job', '', '',
       1761000000000000103, 1761100000000000001, NOW(), NULL, NULL, 'Quartz 调度管理菜单（新增，docs §5.7）'
WHERE NOT EXISTS (SELECT 1 FROM sys_menu WHERE menu_id = 1761400000000018000);

-- 2) 按钮：任务查询
INSERT INTO sys_menu
  (menu_id, menu_name, parent_id, order_num, path, component, is_frame, is_cache,
   menu_type, visible, status, perms, icon, active_menu, ext,
   create_dept, create_by, create_time, update_by, update_time, remark)
SELECT 1761400000000018001, '任务查询', 1761400000000018000, 1, '', '', '',
       'N', 'Y', 'F', '0', '0', 'monitor:job:list', '#', '', '',
       1761000000000000103, 1761100000000000001, NOW(), NULL, NULL, ''
WHERE NOT EXISTS (SELECT 1 FROM sys_menu WHERE menu_id = 1761400000000018001);

-- 3) 按钮：任务触发
INSERT INTO sys_menu
  (menu_id, menu_name, parent_id, order_num, path, component, is_frame, is_cache,
   menu_type, visible, status, perms, icon, active_menu, ext,
   create_dept, create_by, create_time, update_by, update_time, remark)
SELECT 1761400000000018002, '任务触发', 1761400000000018000, 2, '', '', '',
       'N', 'Y', 'F', '0', '0', 'monitor:job:trigger', '#', '', '',
       1761000000000000103, 1761100000000000001, NOW(), NULL, NULL, ''
WHERE NOT EXISTS (SELECT 1 FROM sys_menu WHERE menu_id = 1761400000000018002);

-- 4) 按钮：任务暂停
INSERT INTO sys_menu
  (menu_id, menu_name, parent_id, order_num, path, component, is_frame, is_cache,
   menu_type, visible, status, perms, icon, active_menu, ext,
   create_dept, create_by, create_time, update_by, update_time, remark)
SELECT 1761400000000018003, '任务暂停', 1761400000000018000, 3, '', '', '',
       'N', 'Y', 'F', '0', '0', 'monitor:job:pause', '#', '', '',
       1761000000000000103, 1761100000000000001, NOW(), NULL, NULL, ''
WHERE NOT EXISTS (SELECT 1 FROM sys_menu WHERE menu_id = 1761400000000018003);

-- 5) 按钮：任务恢复
INSERT INTO sys_menu
  (menu_id, menu_name, parent_id, order_num, path, component, is_frame, is_cache,
   menu_type, visible, status, perms, icon, active_menu, ext,
   create_dept, create_by, create_time, update_by, update_time, remark)
SELECT 1761400000000018004, '任务恢复', 1761400000000018000, 4, '', '', '',
       'N', 'Y', 'F', '0', '0', 'monitor:job:resume', '#', '', '',
       1761000000000000103, 1761100000000000001, NOW(), NULL, NULL, ''
WHERE NOT EXISTS (SELECT 1 FROM sys_menu WHERE menu_id = 1761400000000018004);

-- 说明：Oracle 执行时 NOW() 改为 SYSDATE；PostgreSQL 执行时 NOW() 原生支持。
-- 授权：在「系统管理 → 菜单管理」勾选新增菜单赋给对应角色，或将角色加入
--       sys_role_menu（本种子不写角色表，保持"新增、不修改源端"）。