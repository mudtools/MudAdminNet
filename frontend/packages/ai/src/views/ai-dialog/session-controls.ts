/**
 * 会话组合式函数向 runtime / actions 暴露的回调集合。
 *
 * 壳按「会话 → 动作 → 运行时 → 附件」顺序创建，把会话组合式函数的真实实现
 * 直接传入 runtime / actions，不再使用先占位后回填的可变对象。
 */
export interface AiDialogSessionControls {
  /** 作废在途历史加载并清理压缩记录与恢复重试定时器 */
  invalidateSessionLoad: () => void;
  /** 全量刷新会话列表 */
  refreshSessions: () => Promise<void>;
  /** 仅在展示侧栏时刷新会话列表 */
  refreshSessionsIfVisible: () => void;
}
