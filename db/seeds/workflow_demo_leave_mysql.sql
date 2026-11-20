-- ----------------------------------------------------------------------------
-- 工作流演示流程：demo_leave（请假单 → 部门经理审批 → 结束）
-- 说明：
--   1) 依赖 db/seeds/workflow_dict_mysql.sql（leave_type / wf_business_status 字典）。
--   2) 办理人：申请人节点用 ${initiator}；审批节点用 role:2（普通角色），
--      可在设计器中改为具体用户/部门/岗位，或直接改 permission_flag。
--   3) 主键使用固定段（900001~900099），便于幂等重跑前先 DELETE。
--   4) 与后端联调：请假单「提交并起流程」时 flowCode 传 demo_leave。
--   5) form_path 存业务页面**真实路由**（菜单 工作流/请假申请 拼出 /workflow/leave），
--      前端 register.ts 的 flowComponentsMap 用同一字符串作为 key: 既用于审批页渲染业务字段，
--      也用于审批页「重新编辑」跳转业务单据。
-- ----------------------------------------------------------------------------

-- 流程定义
INSERT INTO flow_definition
(id, flow_code, flow_name, model_value, category, version, is_publish, form_custom, form_path,
 activity_status, listener_type, listener_path, ext, def_config, create_time, create_by)
VALUES
(900001, 'demo_leave', '请假流程', 'CLASSICS', '100', '1', 1, 'N', '/workflow/leave', 1, NULL, NULL, NULL, NULL, NOW(), 1);

-- 节点（start → apply → manager → end）
INSERT INTO flow_node
(id, node_type, definition_id, node_code, node_name, permission_flag, node_ratio, coordinate,
 any_node_skip, listener_type, listener_path, form_custom, form_path, ext, event_type, event_name,
 attached_to_node_code, interrupting, create_time, create_by)
VALUES
(900010, 0, 900001, 'start', '开始', NULL, '0', '150,200|150,200|0,0|0,0', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NOW(), 1),
(900011, 1, 900001, 'apply', '申请人', '${initiator}', '0', '300,200|300,200|0,0|0,0', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NOW(), 1),
(900012, 1, 900001, 'manager', '部门经理', 'role:2', '0', '450,200|450,200|0,0|0,0', NULL, NULL, NULL, NULL, NULL,
 '[{"code":"ButtonPermissionEnum","value":"back,copy,file"},{"code":"VariablesEnum","value":"leaveDays,leaveType"}]',
 NULL, NULL, NULL, NULL, NOW(), 1),
(900013, 2, 900001, 'end', '结束', NULL, '0', '600,200|600,200|0,0|0,0', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NOW(), 1);

-- 跳转（申请人节点支持退回）
INSERT INTO flow_skip
(id, definition_id, now_node_code, now_node_type, next_node_code, next_node_type, skip_name, skip_type,
 skip_condition, coordinate, create_time, create_by)
VALUES
(900020, 900001, 'start', 0, 'apply', 1, '开始→申请人', 'PASS', NULL, '220,200|220,200|0,0|0,0', NOW(), 1),
(900021, 900001, 'apply', 1, 'manager', 1, '提交审批', 'PASS', NULL, '370,200|370,200|0,0|0,0', NOW(), 1),
(900022, 900001, 'apply', 1, 'apply', 1, '退回申请人', 'REJECT', NULL, '300,260|300,260|0,0|0,0', NOW(), 1),
(900023, 900001, 'manager', 1, 'end', 2, '审批通过', 'PASS', NULL, '520,200|520,200|0,0|0,0', NOW(), 1),
(900024, 900001, 'manager', 1, 'apply', 1, '驳回申请人', 'REJECT', NULL, '450,260|450,260|0,0|0,0', NOW(), 1);

-- 清理（重跑前手动执行）：
-- DELETE FROM flow_skip   WHERE definition_id = 900001;
-- DELETE FROM flow_node   WHERE definition_id = 900001;
-- DELETE FROM flow_definition WHERE id = 900001;
