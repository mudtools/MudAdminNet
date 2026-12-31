import type { MaybeRef, MaybeRefOrGetter } from 'vue';

import type {
  WorkflowListItem,
  WorkflowPageQuery,
  WorkflowTaskPanel,
} from '../../core/index.js';
import type { WorkflowApiResolver, WorkflowViewContext } from '../api.js';

import { computed, ref, toValue, watch } from 'vue';

import { useWorkflowContext } from '../context.js';
import { useAsyncGuard } from './async-guard.js';

export interface UseWorkflowTaskListOptions {
  api?: WorkflowApiResolver;
  context?: WorkflowViewContext;
  filters?: MaybeRef<Record<string, unknown> | undefined>;
  immediate?: boolean;
  markReadOnOpen?: MaybeRefOrGetter<boolean>;
  pageSize?: MaybeRefOrGetter<number>;
  panel: MaybeRefOrGetter<WorkflowTaskPanel>;
}

export function useWorkflowTaskList(options: UseWorkflowTaskListOptions) {
  const context = options.context ?? useWorkflowContext();
  const resolveApi = () => options.api ?? context.api;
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
  const guard = useAsyncGuard();
  const pendingReads = new Set<string>();

  function resolvePageSize(): number {
    return Math.max(1, toValue(options.pageSize) ?? 10);
  }

  async function fetchPage(
    query: WorkflowPageQuery,
  ): Promise<{ rows: WorkflowListItem[]; total: number }> {
    const api = resolveApi();
    switch (toValue(options.panel)) {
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
    const current = guard.next();
    loading.value = true;
    loadingMore.value = false;
    error.value = '';
    try {
      const result = await fetchPage(
        buildQuery(toValue(options.filters), 1, resolvePageSize()),
      );
      if (!guard.isCurrent(current)) return;
      items.value = result.rows;
      total.value = result.total;
      pageNum.value = 1;
      if (!selectedId.value) {
        selectedId.value = items.value[0]?.id;
      } else if (!items.value.some((item) => item.id === selectedId.value)) {
        selectedId.value = items.value[0]?.id;
      }
      if (selectedId.value) {
        void markItemRead(selectedId.value);
      }
    } catch (cause) {
      if (!guard.isCurrent(current)) return;
      error.value = toErrorMessage(cause, '任务列表加载失败');
    } finally {
      if (guard.isCurrent(current)) loading.value = false;
    }
  }

  async function loadMore(): Promise<void> {
    if (loading.value || loadingMore.value || !hasMore.value) return;
    const current = guard.next();
    const nextPage = pageNum.value + 1;
    loadingMore.value = true;
    try {
      const result = await fetchPage(
        buildQuery(toValue(options.filters), nextPage, resolvePageSize()),
      );
      if (!guard.isCurrent(current)) return;
      const existing = new Set(items.value.map((item) => item.id));
      items.value.push(...result.rows.filter((item) => !existing.has(item.id)));
      total.value = result.total;
      pageNum.value = nextPage;
    } catch (cause) {
      if (!guard.isCurrent(current)) return;
      error.value = toErrorMessage(cause, '更多任务加载失败');
    } finally {
      if (guard.isCurrent(current)) loadingMore.value = false;
    }
  }

  async function markItemRead(id: string): Promise<void> {
    if (!toValue(options.markReadOnOpen)) return;
    const item = items.value.find((row) => row.id === id);
    if (!item || !('ccUnread' in item) || !item.ccUnread) return;
    if (pendingReads.has(id)) return;
    pendingReads.add(id);
    try {
      await resolveApi().task.markCcRead(item.id);
      item.ccUnread = false;
    } catch (cause) {
      error.value = toErrorMessage(cause, '标记抄送已读失败');
    } finally {
      pendingReads.delete(id);
    }
  }

  async function selectItem(id: string): Promise<void> {
    selectedId.value = id;
    await markItemRead(id);
  }

  watch(
    () => [toValue(options.filters), toValue(options.panel), resolvePageSize()],
    () => {
      void reload();
    },
    { deep: true, immediate: options.immediate ?? true },
  );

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
