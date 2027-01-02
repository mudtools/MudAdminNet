import type { DeepPartial } from '@mud/foundation';

import { reactive } from 'vue';

function cloneValue<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T;
}

/**
 * 表单草稿容器：新增 / 编辑共用同一份响应式草稿。
 * 切内 Tab、换全局风格、切换容器（Dialog ↔ Drawer）都不得重建草稿。
 */
export function useFormDraft<T extends Record<string, any>>(
  createInitial: () => T,
) {
  const draft = reactive(createInitial()) as T;

  function resetDraft(): void {
    Object.assign(draft, cloneValue(createInitial()));
  }

  function patchDraft(patch: DeepPartial<T>): void {
    Object.assign(draft, patch);
  }

  return {
    draft,
    patchDraft,
    resetDraft,
  };
}
