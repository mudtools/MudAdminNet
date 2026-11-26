import { computed, onScopeDispose, ref, watch } from 'vue';
import type { Ref } from 'vue';

import type {
  WorkflowListItem,
  WorkflowPageQuery,
  WorkflowTaskPanel,
} from '../../core/index.js';
import { useWorkflowContext } from '../context.js';
import type {
  WorkflowApiResolver,
  WorkflowViewContext,
} from '../api.js';

export interface UseWorkflowTaskListOptions {
  api?: WorkflowApiResolver;
  context?: WorkflowViewContext;
  filters?: Ref<Record<string, unknown>>;
  immediate?: boolean;
  markReadOnOpen?: boolean;
  pageSize?: number;
  panel: WorkflowTaskPanel;
}

export function useWorkflowTaskList(options: UseWorkflowTaskListOptions) {
  const context = options.context ?? useWorkflowContext();
  const api = options.api ?? context.api;
  const pageSize = Math.max(1, options.pageSize ?? 10);
  const items = ref<WorkflowListItem[]>([]);
  const selectedId = ref<null | string>();
  const loading = ref(false);
  const loadingMore = ref(false);
  const error = ref('');
  const total = ref(0);
  const pageNum = ref(1);
  const hasMore = computed(() => items.value.length < total.value);
  const selectedItem = computed(
    () => items.value.find((item) => item.id === selectedId.value) ?? null,
  );
  let token = 0;
  let disposed = false;

  async function fetchPage(
    query: WorkflowPageQuery,
  ): Promise<{ rows: WorkflowListItem[]; total: number }> {
    switch (options.panel) {
      case 'copies': {
        return api.task.pageCopies(query);
      }
      case 'finished': {
        return api.task.pageFinished(query);
      }
      case 'instances': {
        return api.task.pageInstances(query);
      }
      case 'waiting': {
        return api.task.pageWaiting(query);
      }
    }
  }

  async function reload(): Promise<void> {
    const current = ++token;
    loading.value = true;
    loadingMore.value = false;
    error.value = '';
    try {
      const result = await fetchPage(
        buildQuery(options.filters?.value, 1, pageSize),
      );
      if (disposed || current !== token) return;
      items.value = result.rows;
      total.value = result.total;
      pageNum.value = 1;
      if (!selectedId.value) {
        selectedId.value = items.value[0]?.id;
      } else if (
        !items.value.some((item) => item.id === selectedId.value)
      ) {
        selectedId.value = items.value[0]?.id;
      }
    } catch (cause) {
      if (disposed || current !== token) return;
      error.value = toErrorMessage(cause, '任务列表加载失败');
    } finally {
      if (!disposed && current === token) loading.value = false;
    }
  }

  async function loadMore(): Promise<void> {
    if (loading.value || loadingMore.value || !hasMore.value) return;
    const current = token;
    const nextPage = pageNum.value + 1;
    loadingMore.value = true;
    try {
      const result = await fetchPage(
        buildQuery(options.filters?.value, nextPage, pageSize),
      );
      if (disposed || current !== token) return;
      const existing = new Set(items.value.map((item) => item.id));
      items.value.push(
        ...result.rows.filter((item) => !existing.has(item.id)),
      );
      total.value = result.total;
      pageNum.value = nextPage;
    } catch (cause) {
      if (disposed || current !== token) return;
      error.value = toErrorMessage(cause, '更多任务加载失败');
    } finally {
      if (!disposed && current === token) loadingMore.value = false;
    }
  }

  async function selectItem(id: string): Promise<void> {
    selectedId.value = id;
    if (!options.markReadOnOpen) return;
    const item = items.value.find((row) => row.id === id);
    if (!item || !('ccUnread' in item) || !item.ccUnread) return;
    try {
      await api.task.markCcRead(item.id);
      item.ccUnread = false;
    } catch (cause) {
      error.value = toErrorMessage(cause, '标记抄送已读失败');
    }
  }

  watch(
    () => [options.filters?.value, options.panel, pageSize],
    () => {
      void reload();
    },
    { deep: true, immediate: options.immediate ?? true },
  );

  onScopeDispose(() => {
    disposed = true;
    token += 1;
  });

  return {
    error,
    hasMore,
    items,
    loadMore,
    loading,
    loadingMore,
    reload,
    selectedId,
    selectedItem,
    selectItem,
    total,
  };
}

function buildQuery(
  filters: Record<string, unknown> | undefined,
  pageNum: number,
  pageSize: number,
): WorkflowPageQuery {
  const cleaned = Object.fromEntries(
    Object.entries(filters ?? {}).filter(
      ([, value]) => value !== '' && value !== null && value !== undefined,
    ),
  );
  return { ...cleaned, pageNum, pageSize };
}

function toErrorMessage(error: unknown, fallback: string): string {
  return error instanceof Error && error.message ? error.message : fallback;
}
