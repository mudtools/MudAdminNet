-- ============================================================================
-- RuoYi.Net 消费者收件箱（Inbox）建表脚本（MySQL 8）
-- ----------------------------------------------------------------------------
-- 背景：Outbox 至少一次投递，消费侧用 (message_id, handler_name) 唯一键做幂等；
--       收件箱记录与消费副作用同事务写入，重复投递直接跳过。
-- 保留：默认 30 天（Outbox:InboxRetentionDays），必须不短于 Outbox 保留期 + 最大重试窗口。
-- ============================================================================
CREATE TABLE IF NOT EXISTS sys_event_inbox (
  message_id   BIGINT       NOT NULL COMMENT '发件箱行 ID',
  handler_name VARCHAR(300) NOT NULL COMMENT '处理器 FullName',
  processed_at DATETIME     NOT NULL COMMENT '处理完成时间（UTC）',
  PRIMARY KEY (message_id, handler_name),
  KEY idx_sys_event_inbox_processed (processed_at)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='领域事件消费者收件箱';
