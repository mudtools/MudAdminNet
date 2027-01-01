import type { ComputedRef, Ref } from 'vue';

import {
  computed,
  nextTick,
  onMounted,
  onScopeDispose,
  reactive,
  ref,
  shallowRef,
} from 'vue';

/** 双视图模式：卡片（面板）或表格列表 */
export type DualViewMode = 'card' | 'table';

/** 行主键类型（共享包不引用应用侧 ID 别名） */
export type RowKey = number | string;

/** 数据加载状态 */
export type DualViewStatus = 'error' | 'idle' | 'loading' | 'success';

/** 卡片视图一页数据，字段与后端分页响应保持一致 */
export interface DualViewPage<T> {
  rows?: T[];
  total?: number;
}

/** 分页参数，供 buildQuery 拼接查询条件 */
export interface DualViewPageParams {
  pageNum: number;
  pageSize: number;
}

/** 表格侧能力：由页面提供，组合式函数在切视图 / 刷新 / 搜索时回调 */
export interface DualViewTableActions {
  /** 当前页刷新（工具栏刷新、编辑删除后的重载） */
  refresh: () => Promise<void> | void;
  /** 提交筛选条件后的查询，省略时复用 refresh */
  search?: (values: Record<string, any>) => Promise<void> | void;
}

/** 表格桥接：读取分页/勾选、按共享状态驱动查询 */
export interface DualViewTableBridge extends DualViewTableActions {
  /** 按指定筛选与页码驱动 vxe 查询（内部设置 pager 当前页/条数后 commitProxy） */
  queryAtPage?: (
    values: Record<string, any>,
    page: DualViewPageParams,
  ) => Promise<void> | void;
  /** 切视图前读取表格当前页码/条数（在表格 DOM 销毁前调用） */
  getPage?: () => DualViewPageParams | undefined;
  /** 读取表格当前勾选行主键 */
  getCheckedKeys?: () => RowKey[];
}

export interface DualViewListOptionsBase<T> {
  buildQuery?: (
    values: Record<string, any>,
    page: DualViewPageParams,
  ) => Record<string, any>;
  defaultView?: DualViewMode;
  /** 本地全量模式的过滤/排序纯函数 */
  localFilter?: (rows: T[], query: Record<string, any>) => T[];
  onError?: (error: unknown) => void;
  onViewChange?: (mode: DualViewMode) => Promise<void> | void;
  /** 卡片与表格共用每页条数，默认 12 */
  pageSize?: number;
  /** 每页条数选项，默认 [12, 24, 48] */
  pageSizeOptions?: number[];
  /** 视图模式持久化后缀，按 mud:view-mode:{suffix} 存取 */
  persistKey?: string;
  table?: DualViewTableBridge;
}

/** 判别联合强制二选一：传 listAll（本地全量）或 fetch（远端分页） */
export type UseDualViewListOptions<T> = DualViewListOptionsBase<T> &
  (
    | {
        fetch: (
          query: Record<string, any>,
        ) => DualViewPage<T> | Promise<DualViewPage<T> | undefined> | undefined;
        listAll?: never;
      }
    | { fetch?: never; listAll: () => Promise<T[]> }
  );

export interface DualViewListResult<T> {
  /** 当前视图模式（模板经 setViewMode 切换，不直接赋值） */
  viewMode: Ref<DualViewMode>;
  /** 统一分页状态，卡片与表格共用 */
  page: DualViewPageParams;
  /** 当前页卡片数据 */
  cardRows: Ref<T[]>;
  /** 当前筛选结果总数 */
  cardTotal: Ref<number>;
  /** 数据加载状态 */
  status: Ref<DualViewStatus>;
  /** status 为 loading 的只读快捷视图 */
  loading: ComputedRef<boolean>;
  /** 后台静默刷新中（保留快照） */
  refreshing: Ref<boolean>;
  /** 最近一次加载错误 */
  error: Ref<unknown>;
  /** 最近一次提交的筛选条件 */
  currentValues: Ref<Record<string, any>>;
  /** 跨视图共享选中主键 */
  selectedKeys: Ref<RowKey[]>;
  /** 受控视图切换（先同步表格分页与勾选快照，再切换并加载） */
  setViewMode: (mode: DualViewMode) => Promise<void>;
  /** 统一分页入口 */
  setPage: (pageNum: number, pageSize?: number) => Promise<void>;
  /** CardViewPanel 分页事件入口（与 setPage 等价） */
  handleCardPageChange: (pageNum: number, pageSize?: number) => Promise<void>;
  /** 搜索提交：更新条件、页码归 1，再按模式刷新 */
  handleSearchSubmit: (values?: Record<string, any>) => Promise<void>;
  /** 搜索重置 */
  handleSearchReset: () => Promise<void>;
  /** 表格分页变化写回共享分页（不重复发起请求） */
  handleTablePageChange: (page: DualViewPageParams) => void;
  /** 加载当前视图数据；silent 保留快照 */
  loadCards: (silent?: boolean, force?: boolean) => Promise<void>;
  /** 刷新当前视图；silent: true 保留快照并显示细进度条 */
  refresh: (options?: { silent?: boolean }) => Promise<void>;
  /** 本地全量模式：确保全量数据已加载 */
  ensureLoaded: (force?: boolean) => Promise<T[]>;
  /** 本地全量模式：按页码生成切片并返回（供表格代理查询复用） */
  getLocalPage: (
    page: DualViewPageParams,
  ) => Promise<{ rows: T[]; total: number }>;
  /** 切换单个主键选中态 */
  toggleSelection: (key: RowKey, checked: boolean) => void;
  /** 整体设置选中主键集合 */
  setSelection: (keys: RowKey[]) => void;
  /** 清空选中 */
  clearSelection: () => void;
  /** 判断主键是否选中 */
  isSelected: (key: RowKey) => boolean;
  /** 表格分页配置默认值（与卡片共享页大小与选项） */
  tablePagerDefaults: ComputedRef<{ pageSize: number; pageSizes: number[] }>;
}

export const DUAL_VIEW_PAGE_SIZE = 12;
export const DUAL_VIEW_PAGE_SIZE_OPTIONS = [12, 24, 48];
export const tablePagerDefaults = {
  pageSize: DUAL_VIEW_PAGE_SIZE,
  pageSizes: [...DUAL_VIEW_PAGE_SIZE_OPTIONS],
};

/** 视图模式持久化键前缀，与其它本地键共用 mud 命名空间 */
const VIEW_MODE_STORAGE_PREFIX = 'mud:view-mode:';

function readPersistedViewMode(suffix: string): DualViewMode | undefined {
  try {
    const value = globalThis.localStorage?.getItem(
      `${VIEW_MODE_STORAGE_PREFIX}${suffix}`,
    );
    return value === 'card' || value === 'table' ? value : undefined;
  } catch {
    return undefined;
  }
}

function persistViewMode(suffix: string, mode: DualViewMode): void {
  try {
    globalThis.localStorage?.setItem(
      `${VIEW_MODE_STORAGE_PREFIX}${suffix}`,
      mode,
    );
  } catch {
    // 隐私模式或配额不足时仅本次会话生效，不影响功能
  }
}

function normalizeKeys(keys: RowKey[]): RowKey[] {
  const seen = new Set<string>();
  const result: RowKey[] = [];
  for (const key of keys) {
    const text = String(key);
    if (!seen.has(text)) {
      seen.add(text);
      result.push(key);
    }
  }
  return result;
}

function sameKey(left: RowKey, right: RowKey): boolean {
  return String(left) === String(right);
}

/**
 * 双视图（卡片 / 表格）列表的统一查询、分页、排序、选中状态机。
 *
 * 支持本地全量缓存模式（传 listAll）：首次加载后筛选、翻页、切页大小、
 * 切换视图都在内存完成，不再重复请求接口；远端分页模式仍走 fetch。
 */
export function useDualViewList<T extends Record<string, any>>(
  options: UseDualViewListOptions<T>,
): DualViewListResult<T> {
  const listAll = options.listAll;
  const fetchFn = options.fetch;
  const isLocal = typeof listAll === 'function';
  const initialPageSize = options.pageSize ?? DUAL_VIEW_PAGE_SIZE;
  const pageSizeOptions = [
    ...(options.pageSizeOptions ?? DUAL_VIEW_PAGE_SIZE_OPTIONS),
  ];

  const viewMode = ref<DualViewMode>(
    options.persistKey
      ? (readPersistedViewMode(options.persistKey) ??
          options.defaultView ??
          'card')
      : (options.defaultView ?? 'card'),
  );
  const page = reactive<DualViewPageParams>({
    pageNum: 1,
    pageSize: initialPageSize,
  });
  const cardRows = ref([]) as Ref<T[]>;
  const cardTotal = ref(0);
  const status = ref<DualViewStatus>('idle');
  const refreshing = ref(false);
  const error = ref<unknown>(null);
  const loading = computed(() => status.value === 'loading');
  const currentValues = ref<Record<string, any>>({});
  const selectedKeys = ref([]) as Ref<RowKey[]>;
  const pagerDefaults = computed(() => ({
    pageSize: page.pageSize,
    pageSizes: [...pageSizeOptions],
  }));

  /** 本地全量缓存 */
  const allRows = shallowRef([]) as Ref<T[]>;
  let loadedOnce = false;

  let loadSeq = 0;
  let disposed = false;

  onScopeDispose(() => {
    disposed = true;
    loadSeq += 1;
  });

  async function ensureLoaded(force = false): Promise<T[]> {
    if (!isLocal || !listAll) {
      return allRows.value;
    }
    if (!loadedOnce || force) {
      const rows = await listAll();
      allRows.value = rows ?? [];
      loadedOnce = true;
    }
    return allRows.value;
  }

  function computeLocalSlice(override?: DualViewPageParams): void {
    if (override) {
      page.pageNum = Math.max(1, Math.floor(override.pageNum) || 1);
      page.pageSize = Math.max(1, override.pageSize);
    }
    const filtered = options.localFilter
      ? options.localFilter(allRows.value, currentValues.value)
      : allRows.value;
    const total = filtered.length;
    const size = Math.max(1, page.pageSize);
    const maxPage = Math.max(1, Math.ceil(total / size));
    if (page.pageNum > maxPage) {
      page.pageNum = maxPage;
    }
    if (page.pageNum < 1) {
      page.pageNum = 1;
    }
    const start = (page.pageNum - 1) * size;
    cardRows.value = filtered.slice(start, start + size);
    cardTotal.value = total;
  }

  async function getLocalPage(
    pageParam: DualViewPageParams,
  ): Promise<{ rows: T[]; total: number }> {
    if (!isLocal) {
      return { rows: cardRows.value, total: cardTotal.value };
    }
    await ensureLoaded(false);
    computeLocalSlice({ ...pageParam });
    return { rows: [...cardRows.value], total: cardTotal.value };
  }

  async function loadCards(silent = false, force = false): Promise<void> {
    const seq = ++loadSeq;
    const hasSnapshot = cardRows.value.length > 0;
    if (silent || hasSnapshot) {
      refreshing.value = true;
    } else {
      status.value = 'loading';
    }
    try {
      if (isLocal) {
        await ensureLoaded(force);
        if (disposed || seq !== loadSeq) {
          return;
        }
        computeLocalSlice();
        status.value = 'success';
        error.value = null;
        return;
      }
      if (!fetchFn) {
        status.value = 'success';
        return;
      }
      const pageParam = { pageNum: page.pageNum, pageSize: page.pageSize };
      const query = options.buildQuery
        ? options.buildQuery(currentValues.value, pageParam)
        : { ...currentValues.value, ...pageParam };
      const result = await fetchFn(query);
      if (disposed || seq !== loadSeq) {
        return;
      }
      cardRows.value = result?.rows ?? [];
      cardTotal.value = Number(result?.total ?? cardRows.value.length);
      if (cardRows.value.length === 0 && page.pageNum > 1) {
        page.pageNum -= 1;
        await loadCards(silent, force);
        return;
      }
      status.value = 'success';
      error.value = null;
    } catch (caught) {
      if (disposed || seq !== loadSeq) {
        return;
      }
      status.value = 'error';
      error.value = caught;
      options.onError?.(caught);
    } finally {
      if (seq === loadSeq) {
        refreshing.value = false;
      }
    }
  }

  async function refresh(refreshOptions?: { silent?: boolean }): Promise<void> {
    const silent = refreshOptions?.silent === true;
    if (isLocal) {
      if (viewMode.value === 'table' && options.table) {
        if (silent || cardRows.value.length > 0) {
          refreshing.value = true;
        } else {
          status.value = 'loading';
        }
        try {
          await ensureLoaded(true);
          computeLocalSlice();
          await options.table.refresh();
          status.value = 'success';
          error.value = null;
        } catch (caught) {
          status.value = 'error';
          error.value = caught;
          options.onError?.(caught);
        } finally {
          refreshing.value = false;
        }
        return;
      }
      await loadCards(silent, true);
      return;
    }
    if (viewMode.value === 'table' && options.table) {
      await options.table.refresh();
      return;
    }
    await loadCards(silent);
  }

  async function setViewMode(next: DualViewMode): Promise<void> {
    if (next === viewMode.value) {
      return;
    }
    if (viewMode.value === 'table') {
      const tablePage = options.table?.getPage?.();
      if (tablePage) {
        page.pageNum = Math.max(1, Math.floor(tablePage.pageNum) || 1);
        page.pageSize = Math.max(1, tablePage.pageSize);
      }
      const checked = options.table?.getCheckedKeys?.();
      if (checked) {
        selectedKeys.value = normalizeKeys(checked);
      }
    }
    viewMode.value = next;
    if (options.persistKey) {
      persistViewMode(options.persistKey, next);
    }
    await options.onViewChange?.(next);
    if (next === 'card') {
      await loadCards();
      return;
    }
    await nextTick();
    if (isLocal) {
      if (options.table?.queryAtPage) {
        await options.table.queryAtPage(currentValues.value, { ...page });
      } else if (options.table?.search) {
        await options.table.search(currentValues.value);
      } else {
        await options.table?.refresh();
      }
      return;
    }
    if (options.table?.queryAtPage) {
      await options.table.queryAtPage(currentValues.value, { ...page });
    } else {
      await options.table?.refresh();
    }
  }

  async function handleSearchSubmit(
    values: Record<string, any> = {},
  ): Promise<void> {
    currentValues.value = values;
    page.pageNum = 1;
    if (isLocal) {
      try {
        await ensureLoaded(false);
        if (disposed) {
          return;
        }
        computeLocalSlice();
        status.value = 'success';
        error.value = null;
      } catch (caught) {
        status.value = 'error';
        error.value = caught;
        options.onError?.(caught);
        return;
      }
      if (viewMode.value === 'table' && options.table) {
        await (options.table.search ?? options.table.refresh)(values);
      }
      return;
    }
    if (viewMode.value === 'table' && options.table) {
      await (options.table.search ?? options.table.refresh)(values);
      return;
    }
    await loadCards();
  }

  async function handleSearchReset(): Promise<void> {
    await handleSearchSubmit({});
  }

  async function setPage(nextPageNum: number, nextPageSize?: number) {
    const size = nextPageSize ?? page.pageSize;
    page.pageSize = Math.max(1, size);
    page.pageNum = Math.max(1, Math.floor(nextPageNum) || 1);
    if (isLocal) {
      computeLocalSlice();
      if (viewMode.value === 'table' && options.table) {
        if (options.table.queryAtPage) {
          await options.table.queryAtPage(currentValues.value, { ...page });
        } else {
          await options.table.refresh();
        }
      }
      return;
    }
    if (viewMode.value === 'table' && options.table) {
      if (options.table.queryAtPage) {
        await options.table.queryAtPage(currentValues.value, { ...page });
      } else {
        await options.table.refresh();
      }
      return;
    }
    await loadCards();
  }

  async function handleCardPageChange(
    nextPageNum: number,
    nextPageSize?: number,
  ) {
    await setPage(nextPageNum, nextPageSize);
  }

  function handleTablePageChange(next: DualViewPageParams): void {
    page.pageNum = Math.max(1, Math.floor(next.pageNum) || 1);
    page.pageSize = Math.max(1, next.pageSize);
  }

  function toggleSelection(key: RowKey, checked: boolean): void {
    if (checked) {
      if (!selectedKeys.value.some((item) => sameKey(item, key))) {
        selectedKeys.value = [...selectedKeys.value, key];
      }
      return;
    }
    selectedKeys.value = selectedKeys.value.filter(
      (item) => !sameKey(item, key),
    );
  }

  function setSelection(keys: RowKey[]): void {
    selectedKeys.value = normalizeKeys(keys);
  }

  function clearSelection(): void {
    selectedKeys.value = [];
  }

  function isSelected(key: RowKey): boolean {
    return selectedKeys.value.some((item) => sameKey(item, key));
  }

  onMounted(() => {
    if (viewMode.value === 'card') {
      void loadCards();
    }
  });

  return {
    cardRows,
    cardTotal,
    clearSelection,
    currentValues,
    ensureLoaded,
    error,
    getLocalPage,
    handleCardPageChange,
    handleSearchReset,
    handleSearchSubmit,
    handleTablePageChange,
    isSelected,
    loadCards,
    loading,
    page,
    refresh,
    refreshing,
    selectedKeys,
    setPage,
    setSelection,
    setViewMode,
    status,
    tablePagerDefaults: pagerDefaults,
    toggleSelection,
    viewMode,
  };
}
