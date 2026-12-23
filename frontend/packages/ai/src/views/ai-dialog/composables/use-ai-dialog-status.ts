import type { SetAiTurnFeedbackRequest } from '@mud/contracts/ai';
import type { AiApi, AiChatBubble } from '@mud/core/ai';

import type { ComputedRef, Ref } from 'vue';

import { computed } from 'vue';

import { useAiFeedback } from '@mud/core/ai';

export interface AiDialogFeedbackStatus {
  clearFeedback: (messageId: string) => Promise<boolean>;
  closeStatusError: () => void;
  closeStatusNotice: () => void;
  isPending: (messageId: string) => boolean;
  setFeedback: (
    messageId: string,
    payload: SetAiTurnFeedbackRequest,
  ) => Promise<boolean>;
  statusError: ComputedRef<string>;
  statusNotice: ComputedRef<string>;
}

/**
 * 回答反馈（PRD-33 FR-3）与顶部状态条的装配：
 * - 反馈与消息列表同源，乐观更新 + 失败回滚；
 * - 错误与成功提示并入顶部状态条，避免在气泡附近再堆一条横幅。
 */
export function useAiDialogFeedbackStatus(deps: {
  api: AiApi;
  chatError: Ref<string>;
  chatNotice: Ref<string>;
  clearChatError: () => void;
  clearChatNotice: () => void;
  messages: Ref<AiChatBubble[]>;
  sessionId: Ref<string>;
}): AiDialogFeedbackStatus {
  const feedback = useAiFeedback(deps);

  const statusError = computed(
    () => feedback.error.value || deps.chatError.value,
  );
  const statusNotice = computed(
    () => feedback.notice.value?.text ?? deps.chatNotice.value,
  );

  function closeStatusError() {
    feedback.clearError();
    deps.clearChatError();
  }

  function closeStatusNotice() {
    feedback.clearNotice();
    deps.clearChatNotice();
  }

  return {
    clearFeedback: feedback.clearFeedback,
    closeStatusError,
    closeStatusNotice,
    isPending: feedback.isPending,
    setFeedback: feedback.setFeedback,
    statusError,
    statusNotice,
  };
}
