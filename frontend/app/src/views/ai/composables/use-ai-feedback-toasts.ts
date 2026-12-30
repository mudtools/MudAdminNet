import type { useAiFeedback } from '@mud/core/ai';

import { watch } from 'vue';

import { showToast } from '@/adapters/mobile-ui';

type FeedbackFlow = ReturnType<typeof useAiFeedback>;

/** 反馈与错误提示统一走轻量 toast，避免在气泡附近再堆一条横幅。 */
export function useAiFeedbackToasts(feedback: FeedbackFlow) {
  watch(
    () => feedback.notice.value,
    (notice) => {
      if (notice) showToast(notice.text);
    },
  );
  watch(
    () => feedback.error.value,
    (message) => {
      if (message) showToast(message);
    },
  );
}
