-- 工作流表审计列补齐（统一 LogicalDeleteEntity 基类所需）
-- 背景：源 warm-flow 核心表仅有 create_by/create_time/update_by/update_time/del_flag，
--       没有 create_dept；flow_his_task 连 create_by/update_by 也没有。
--       本端实体统一继承 LogicalDeleteEntity（含 create_dept），映射门禁要求每个可写属性都有列，
--       故以升级脚本补齐；不修改其它既有列。
-- 使用：对既有库执行一次（MySQL 8 不支持 ADD COLUMN IF NOT EXISTS，重复执行前请先确认列是否存在）。

ALTER TABLE `flow_definition`
    ADD COLUMN `create_dept` bigint(20) DEFAULT NULL COMMENT '创建部门';

ALTER TABLE `flow_node`
    ADD COLUMN `create_dept` bigint(20) DEFAULT NULL COMMENT '创建部门';

ALTER TABLE `flow_skip`
    ADD COLUMN `create_dept` bigint(20) DEFAULT NULL COMMENT '创建部门';

ALTER TABLE `flow_instance`
    ADD COLUMN `create_dept` bigint(20) DEFAULT NULL COMMENT '创建部门';

ALTER TABLE `flow_task`
    ADD COLUMN `create_dept` bigint(20) DEFAULT NULL COMMENT '创建部门';

ALTER TABLE `flow_user`
    ADD COLUMN `create_dept` bigint(20) DEFAULT NULL COMMENT '创建部门';

-- flow_his_task：源表只有 create_time/update_time，审计列一并补齐
ALTER TABLE `flow_his_task`
    ADD COLUMN `create_by`   bigint(20) DEFAULT NULL COMMENT '创建人',
    ADD COLUMN `update_by`   bigint(20) DEFAULT NULL COMMENT '更新人',
    ADD COLUMN `create_dept` bigint(20) DEFAULT NULL COMMENT '创建部门';