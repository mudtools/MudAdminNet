-- 工作流模块查询索引（MySQL 8.0，可选优化；不新增表/列，Schema 仍以源库为准）
-- 背景：
--   1) flow_event_wait 的到期扫描与过期租约回收按 (status, lock_until) 过滤，单列 status 索引选择性不足；
--   2) flow_task 按 (instance_id, node_code) 定位节点待办（事件唤醒、汇聚判定）。
-- 说明：索引对现有单列索引为补充，可在业务低峰执行；脚本幂等，重复执行不会报错。

DROP PROCEDURE IF EXISTS workflow_add_index_if_absent;

DELIMITER $$
CREATE PROCEDURE workflow_add_index_if_absent(
    IN p_table VARCHAR(64),
    IN p_index VARCHAR(64),
    IN p_columns VARCHAR(255))
BEGIN
    DECLARE existing INT DEFAULT 0;

    SELECT COUNT(1) INTO existing
    FROM information_schema.statistics
    WHERE table_schema = DATABASE()
      AND table_name = p_table
      AND index_name = p_index;

    IF existing = 0 THEN
        SET @ddl = CONCAT('ALTER TABLE `', p_table, '` ADD INDEX `', p_index, '` (', p_columns, ')');
        PREPARE stmt FROM @ddl;
        EXECUTE stmt;
        DEALLOCATE PREPARE stmt;
    END IF;
END$$
DELIMITER ;

CALL workflow_add_index_if_absent('flow_event_wait', 'idx_flow_event_wait_status_lock', '`status`, `lock_until`');
CALL workflow_add_index_if_absent('flow_task', 'idx_flow_task_instance_node', '`instance_id`, `node_code`');

DROP PROCEDURE IF EXISTS workflow_add_index_if_absent;
