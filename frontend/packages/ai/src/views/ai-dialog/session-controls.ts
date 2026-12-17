/**
 * 会话组合式函数向 runtime / actions 暴露的回调集合。
 *
 * runtime 与 actions 需要先于 sessions 组合式函数构造（前者提供 confirmPlatform、
 * picking 等能力），但它们的“清空 / 切换模型 / 恢复默认”又要回调会话侧行为。
 * 壳在 sessions 就绪后回填这三个回调，事件与 onMounted 都发生在此之后，因此不存在空指针。
 */
export interface AiDialogSessionControls {
  /** 作废在途历史加载并清理压缩记录与恢复重试定时器 */
  invalidateSessionLoad: () => void;
  /** 全量刷新会话列表 */
  refreshSessions: () => Promise<void>;
  /** 仅在展示侧栏时刷新会话列表 */
  refreshSessionsIfVisible: () => void;
}

export function createAiDialogSessionControls(): AiDialogSessionControls {
  return {
    invalidateSessionLoad: () => {},
    refreshSessions: async () => {},
    refreshSessionsIfVisible: () => {},
  };
}
