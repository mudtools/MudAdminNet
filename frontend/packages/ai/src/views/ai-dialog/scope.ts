import type { ComputedRef } from 'vue';

import type { AiDialogProps } from './dialog-props';

import { computed } from 'vue';

/** 库内问答：锁定单个知识库作用域，不允许在面板内切换智能体 */
export function useIsScoped(props: AiDialogProps): ComputedRef<boolean> {
  return computed(
    () => props.knowledgeBaseId !== null && props.knowledgeBaseId !== undefined,
  );
}

/**
 * 是否把活跃会话定位写入本地：仅独立对话入口（有会话侧栏、非预览、非锁定面板）。
 * 库内问答面板与草稿预览共用同一组件，不能覆盖主对话页记住的会话。
 */
export function usePersistActiveSession(
  props: AiDialogProps,
  isScoped: ComputedRef<boolean>,
): ComputedRef<boolean> {
  return computed(
    () =>
      props.showSessionSidebar === true &&
      !isScoped.value &&
      props.previewAgentVersionId === null &&
      props.lockAgent !== true,
  );
}
