-- ============================================================================
-- RuoYi.Net 领域事件发件箱（Outbox）建表脚本（MySQL 8）
-- ----------------------------------------------------------------------------
-- 背景：根事务提交前把领域事件与业务数据同事务写入本表，提交后立即派发；
--       失败行保留 status=0，由 DomainEventOutboxRelay 按 next_attempt_at 重试。
-- 约定：UseAutoSyncStructure(false)，本脚本需在部署前手工执行（幂等）。
-- 时间：统一写 UTC；各节点需 NTP 同步（比较按 DATETIME 字面值）。
-- ============================================================================
CREATE TABLE IF NOT EXISTS domain_event_outbox (
  outbox_id       BIGINT        NOT NULL COMMENT '雪花主键',
  event_type      VARCHAR(500)  NOT NULL COMMENT '事件类型（AssemblyQualifiedName）',
  event_name      VARCHAR(200)  NOT NULL COMMENT '事件短类型名',
  payload         LONGTEXT      NOT NULL COMMENT '事件 JSON',
  occurred_at     DATETIME(3)   NOT NULL COMMENT '事件发生时间（UTC）',
  created_at      DATETIME(3)   NOT NULL COMMENT '入队时间（UTC）',
  status          TINYINT       NOT NULL DEFAULT 0 COMMENT '0=待派发 1=已派发 2=死信',
  retry_count     INT           NOT NULL DEFAULT 0 COMMENT '已重试次数',
  next_attempt_at BIGINT        NULL COMMENT '下次可尝试时间（Unix 毫秒）',
  last_error      VARCHAR(2000) NULL COMMENT '最近错误',
  published_at    DATETIME(3)   NULL COMMENT '成功派发时间（UTC）',
  locked_until    BIGINT        NULL COMMENT '租约到期时间（Unix 毫秒）',
  lock_owner      VARCHAR(64)   NULL COMMENT '租约持有者',
  PRIMARY KEY (outbox_id),
  KEY idx_domain_event_outbox_status (status),
  KEY idx_domain_event_outbox_next_attempt (next_attempt_at),
  KEY idx_domain_event_outbox_locked (locked_until)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='领域事件发件箱';
