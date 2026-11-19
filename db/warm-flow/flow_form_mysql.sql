-- 流程表单表（warm-flow 扩展表；上游 SQL 标注"form 开发中"）
-- 说明：源端 ry-vue-plus 库未包含该表，本脚本为 .NET 端新增能力（不改动既有表），
--       列对齐 warm-flow Form 实体与 FormServiceImpl 语义；tenant_id 在 6.X 已无多租户，不建列。
CREATE TABLE IF NOT EXISTS `flow_form`
(
    `id`           bigint(20) UNSIGNED NOT NULL COMMENT '主键id',
    `form_code`    varchar(40)  NOT NULL COMMENT '表单编码',
    `form_name`    varchar(100) NOT NULL COMMENT '表单名称',
    `version`      varchar(20)  NOT NULL COMMENT '表单版本',
    `is_publish`   tinyint(1)   NOT NULL DEFAULT '0' COMMENT '是否发布（0未发布 1已发布 9失效）',
    `form_type`    tinyint(1)            DEFAULT '0' COMMENT '表单类型（0内置表单 存 form_content 1外挂表单 存 form_path）',
    `form_path`    varchar(100)          DEFAULT NULL COMMENT '表单路径',
    `form_content` longtext              DEFAULT NULL COMMENT '表单内容',
    `ext`          varchar(400)          DEFAULT NULL COMMENT '表单扩展，用户自行使用',
    `create_by`    bigint(20)            DEFAULT NULL COMMENT '创建人',
    `create_time`  datetime              DEFAULT NULL COMMENT '创建时间',
    `update_by`    bigint(20)            DEFAULT NULL COMMENT '更新人',
    `update_time`  datetime              DEFAULT NULL COMMENT '更新时间',
    `create_dept`  bigint(20)            DEFAULT NULL COMMENT '创建部门',
    `del_flag`     char(1)                DEFAULT '0' COMMENT '删除标志（0存在 1删除）',
    PRIMARY KEY (`id`) USING BTREE,
    KEY `idx_flow_form_code` (`form_code`),
    KEY `idx_flow_form_publish` (`is_publish`)
) ENGINE = InnoDB COMMENT ='流程表单表';