-- ----------------------------------------------------------------------------
-- 工作流模块字典种子（MySQL）
-- 说明：
--   1) 源 ry_workflow.sql 已含工作流菜单权限，但字典项 wf_business_status / wf_task_status
--      在原脚本中使用的是 warm-flow 数字键（1/2/9/13）；本重写实现统一使用语义化字符串，
--      因此需要在目标库补齐本脚本的字典项，否则前端状态列无法回显。
--   2) 每条 INSERT 带固定主键，便于幂等执行（已存在时请先删除同名 dict_type 再执行）。
--   3) leave_type 为请假示例使用的业务字典（test_leave 导出与表单下拉）。
-- ----------------------------------------------------------------------------

-- 1. 字典类型
INSERT INTO sys_dict_type (dict_id, dict_name, dict_type, create_by, create_time, remark)
VALUES (2100, '流程业务状态', 'wf_business_status', 1, NOW(), '工作流实例状态（本端语义化取值）');
INSERT INTO sys_dict_type (dict_id, dict_name, dict_type, create_by, create_time, remark)
VALUES (2101, '流程任务状态', 'wf_task_status', 1, NOW(), '工作流任务状态（本端语义化取值）');
INSERT INTO sys_dict_type (dict_id, dict_name, dict_type, create_by, create_time, remark)
VALUES (2102, '请假类型', 'leave_type', 1, NOW(), '工作流请假示例业务字典');

-- 2. 流程业务状态（WorkflowStatus 常量）
INSERT INTO sys_dict_data (dict_code, dict_sort, dict_label, dict_value, dict_type, list_class, is_default, create_by, create_time)
VALUES (2110, 1, '草稿', 'draft', 'wf_business_status', 'info', 'N', 1, NOW()),
       (2111, 2, '待审核', 'waiting', 'wf_business_status', 'primary', 'N', 1, NOW()),
       (2112, 3, '已退回', 'back', 'wf_business_status', 'warning', 'N', 1, NOW()),
       (2113, 4, '已撤销', 'cancel', 'wf_business_status', 'info', 'N', 1, NOW()),
       (2114, 5, '已完成', 'finish', 'wf_business_status', 'success', 'N', 1, NOW()),
       (2115, 6, '已作废', 'invalid', 'wf_business_status', 'danger', 'N', 1, NOW()),
       (2116, 7, '已终止', 'termination', 'wf_business_status', 'danger', 'N', 1, NOW());

-- 3. 流程任务状态（WorkflowTaskStatus 常量）
INSERT INTO sys_dict_data (dict_code, dict_sort, dict_label, dict_value, dict_type, list_class, is_default, create_by, create_time)
VALUES (2120, 1, '待审批', 'pending', 'wf_task_status', 'primary', 'N', 1, NOW()),
       (2121, 2, '审批通过', 'pass', 'wf_task_status', 'success', 'N', 1, NOW()),
       (2122, 3, '自动通过', 'auto_pass', 'wf_task_status', 'success', 'N', 1, NOW()),
       (2123, 4, '已退回', 'back', 'wf_task_status', 'warning', 'N', 1, NOW()),
       (2124, 5, '已失效', 'invalid', 'wf_task_status', 'info', 'N', 1, NOW()),
       (2125, 6, '已抄送', 'copy', 'wf_task_status', 'info', 'N', 1, NOW()),
       (2126, 7, '已撤销', 'cancel', 'wf_task_status', 'info', 'N', 1, NOW()),
       (2127, 8, '已转办', 'transfer', 'wf_task_status', 'info', 'N', 1, NOW()),
       (2128, 9, '已委派', 'depute', 'wf_task_status', 'info', 'N', 1, NOW()),
       (2129, 10, '已加签', 'add_signature', 'wf_task_status', 'info', 'N', 1, NOW()),
       (2130, 11, '已减签', 'reduction_signature', 'wf_task_status', 'info', 'N', 1, NOW()),
       (2131, 12, '已终止', 'termination', 'wf_task_status', 'danger', 'N', 1, NOW()),
       (2132, 13, '审批中', 'approval', 'wf_task_status', 'primary', 'N', 1, NOW());

-- 4. 请假类型
INSERT INTO sys_dict_data (dict_code, dict_sort, dict_label, dict_value, dict_type, list_class, is_default, create_by, create_time)
VALUES (2140, 1, '事假', '1', 'leave_type', 'info', 'Y', 1, NOW()),
       (2141, 2, '病假', '2', 'leave_type', 'info', 'N', 1, NOW()),
       (2142, 3, '年假', '3', 'leave_type', 'info', 'N', 1, NOW()),
       (2143, 4, '调休', '4', 'leave_type', 'info', 'N', 1, NOW()),
       (2144, 5, '婚假', '5', 'leave_type', 'info', 'N', 1, NOW()),
       (2145, 6, '产假', '6', 'leave_type', 'info', 'N', 1, NOW()),
       (2146, 7, '丧假', '7', 'leave_type', 'info', 'N', 1, NOW());
