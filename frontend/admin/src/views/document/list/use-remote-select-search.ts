import type { Ref } from 'vue';

import { ref } from 'vue';

export interface UseRemoteSelectSearchOptions<T> {
  /** 空关键字：搜索栏需要清空远端候选，弹框内搜索保持既有选项 */
  onEmptyKeyword?: () => void;
  /** 请求失败：默认不再提示，错误反馈由请求层统一给出 */
  onError?: (error: unknown) => void;
  /** 按关键字拉取候选行 */
  fetchRows: (keyword: string) => Promise<null | readonly T[] | undefined>;
  /** 只有最后一次请求的结果会被采纳 */
  onRows: (rows: T[]) => void;
}

/**
 * 远程下拉搜索的竞态收口：请求序号守卫 + loading 只在最后一次请求收尾时复位，
 * 避免快速输入时被旧响应覆盖选项，或较早请求提前结束加载态。
 */
export function useRemoteSelectSearch<T>(
  options: UseRemoteSelectSearchOptions<T>,
): {
  loading: Ref<boolean>;
  search: (keyword: string) => Promise<void>;
} {
  const loading = ref(false);
  let latestId = 0;

  async function search(keyword: string) {
    const trimmed = keyword.trim();
    if (!trimmed) {
      options.onEmptyKeyword?.();
      return;
    }
    const requestId = ++latestId;
    loading.value = true;
    try {
      const rows = await options.fetchRows(trimmed);
      if (requestId !== latestId) {
        return;
      }
      options.onRows([...(rows ?? [])]);
    } catch (caught) {
      if (requestId === latestId) {
        options.onError?.(caught);
      }
    } finally {
      if (requestId === latestId) {
        loading.value = false;
      }
    }
  }

  return { loading, search };
}
