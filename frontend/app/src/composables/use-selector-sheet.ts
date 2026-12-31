import type {
  SelectorItem,
  SelectorMode,
  SelectorSource,
  SelectorStore,
} from '@mud/selectors';

import { computed, onBeforeUnmount, ref, shallowRef, watch } from 'vue';

import { createSelectorStore } from '@mud/selectors';

export interface SelectorSheetProps {
  initialKeys?: string[];
  maxSelect?: number;
  mode: SelectorMode;
  modelValue: boolean;
  pageSize?: number;
  source: SelectorSource;
}

/**
 * 选择抽屉的数据与生命周期编排：store 创建、触底观察、打开时重置与配置变更重建。
 *
 * 组件只保留模板与事件转发；请求竞态与观察器清理全部收在这里。
 */
export function useSelectorSheet(props: SelectorSheetProps) {
  const store = shallowRef<SelectorStore>();
  const sentinel = ref<HTMLElement | null>(null);
  /** 触底加载用 IntersectionObserver；不支持时退回「加载更多」按钮。 */
  const canObserve = typeof IntersectionObserver !== 'undefined';
  let observer: IntersectionObserver | undefined;
  let openSequence = 0;

  const rows = computed<SelectorItem[]>(() => store.value?.rows.value ?? []);
  const selectedKeys = computed<string[]>(
    () => store.value?.selectedKeys.value ?? [],
  );
  const selectedCount = computed(() => selectedKeys.value.length);
  const hasMore = computed(() => store.value?.hasMore.value ?? false);
  const loading = computed(() => store.value?.loading.value ?? false);
  const limitReached = computed(() => store.value?.limitReached.value ?? false);
  const error = computed(() => store.value?.error.value ?? '');
  const keyword = computed({
    get: () => store.value?.keyword.value ?? '',
    set: (value: string) => store.value?.setKeyword(value),
  });

  function ensureStore(): SelectorStore {
    if (!store.value) {
      store.value = createSelectorStore({
        append: true,
        maxSelect: props.maxSelect,
        mode: props.mode,
        pageSize: props.pageSize,
        source: props.source,
      });
    }
    return store.value;
  }

  function observeSentinel(element: HTMLElement | null) {
    if (!canObserve || !element) {
      return;
    }
    // sentinel 随列表增删重建，重建前先断开旧观察器，避免同一页被重复触发加载
    disconnect();
    observer = new IntersectionObserver((entries) => {
      if (entries.some((entry) => entry.isIntersecting)) {
        void loadMore();
      }
    });
    observer.observe(element);
  }

  function disconnect() {
    observer?.disconnect();
    observer = undefined;
  }

  async function loadMore() {
    const current = store.value;
    if (!current || current.loading.value || !current.hasMore.value) {
      return;
    }
    await current.setPage(current.pageNum.value + 1);
  }

  async function open() {
    const sequence = ++openSequence;
    const current = ensureStore();
    current.reset();
    current.setSelected(props.initialKeys ?? []);
    await Promise.all([current.search(), current.loadGroups()]);
    // 快捷关闭/重开或切换数据源后，旧一轮打开流程不得再补做水合
    if (sequence !== openSequence || store.value !== current) {
      return;
    }
    // close() 会断开观察器；复用同一 sentinel 元素时 ref watch 不会再次触发，需在每次打开时重挂
    if (sentinel.value) {
      observeSentinel(sentinel.value);
    }
    await current.resolveMissing();
  }

  function close() {
    openSequence += 1;
    disconnect();
  }

  function search() {
    void store.value?.search();
  }

  function pick(item: SelectorItem) {
    return store.value?.toggle(item) ?? false;
  }

  function snapshot() {
    const current = store.value;
    if (!current) return undefined;
    return {
      items: current.items.value,
      keys: [...current.selectedKeys.value],
    };
  }

  function setSentinel(element: unknown) {
    sentinel.value = element instanceof HTMLElement ? element : null;
  }

  function resetStore() {
    openSequence += 1;
    disconnect();
    store.value?.destroy();
    store.value = undefined;
  }

  watch(
    () => props.modelValue,
    (value) => {
      if (value) {
        void open();
      } else {
        close();
      }
    },
    { immediate: true },
  );

  // 数据源/选择模式变化后旧 store 的缓存与分页都不再适用，必须重建并按当前开关重新加载
  watch(
    () => [props.source, props.mode, props.pageSize, props.maxSelect],
    () => {
      resetStore();
      if (props.modelValue) {
        void open();
      }
    },
  );

  // sentinel 在首屏列表渲染完成后才出现，用 watch 跟随元素生命周期挂载/重建观察器，
  // 避免 open() 的 await 期间元素不存在导致观察器永远挂不上
  watch(sentinel, (element) => {
    observeSentinel(element);
  });

  onBeforeUnmount(() => {
    resetStore();
  });

  return {
    canObserve,
    close,
    error,
    hasMore,
    keyword,
    limitReached,
    loadMore,
    loading,
    pick,
    rows,
    search,
    selectedCount,
    selectedKeys,
    setSentinel,
    snapshot,
  };
}
