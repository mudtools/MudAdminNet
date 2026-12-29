import type { MaybePromise } from '@/types';

import { getCurrentInstance, onBeforeUnmount } from 'vue';

export interface ModalOpenTaskOptions {
  /** 关闭后是否仍调用 finally 回调，默认仅当前打开有效 */
  onError?: (error: unknown) => void;
  onFinally?: () => MaybePromise<void>;
  setLoading?: (loading: boolean) => void;
}

/**
 * 弹窗打开任务守卫：统一管理 loading、错误收口与过期结果丢弃。
 * 回调中的 `isCurrent()` 在每次 await 后校验，快速开关弹窗时旧结果不会覆盖新状态。
 */
export function useModalOpenTask(options: ModalOpenTaskOptions = {}) {
  let currentOpen = 0;
  const { onError, onFinally, setLoading } = options;

  function invalidate() {
    currentOpen++;
    setLoading?.(false);
  }

  async function run(
    isOpen: boolean,
    task: (isCurrent: () => boolean) => Promise<void>,
  ): Promise<null> {
    if (!isOpen) {
      invalidate();
      return null;
    }
    const token = ++currentOpen;
    const isCurrent = () => token === currentOpen;
    setLoading?.(true);
    try {
      await task(isCurrent);
    } catch (error) {
      if (isCurrent()) onError?.(error);
    } finally {
      if (isCurrent()) {
        setLoading?.(false);
        await onFinally?.();
      }
    }
    return null;
  }

  if (getCurrentInstance()) {
    onBeforeUnmount(invalidate);
  }

  return { invalidate, run };
}
