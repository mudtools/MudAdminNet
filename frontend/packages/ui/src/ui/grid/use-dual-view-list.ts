import type { ComputedRef, Ref } from 'vue';

import { computed, onMounted, onScopeDispose, reactive, ref, watch } from 'vue';

/** 双视图模式：卡片（面板）或表格列表 */
export type DualViewMode = 'card' | 'table';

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

export interface UseDualViewListOptions<T> {
  /**
   * 卡片取数。入参为 buildQuery 的产物（未提供 buildQuery 时为「搜索值 + 分页」）。
   * 返回 undefined 视为空页，用于无权限等无需发起请求的场景。
   */
  fetch: (
    query: Record<string, any>,
  ) => DualViewPage<T> | Promise<DualViewPage<T> | undefined> | undefined;
  /**
   * 把搜索表单值映射为后端查询参数。
   * 省略时直接透传搜索值，与表格视图的查询参数保持一致。
   */
  buildQuery?: (
    values: Record<string, any>,
    page: DualViewPageParams,
  ) => Record<string, any>;
  /** 卡片每页条数，默认 12 */
  pageSize?: number;
  /** 是否分页；false 时只取一次全量（如一次性下发的工具清单），默认 true */
  paged?: boolean;
  /** 表格侧能力；纯卡片页面（如工具清单手动灌表）可只实现 refresh */
  table?: DualViewTableActions;
  /** 搜索 / 重置前置回调（如清空跨视图选中态） */
  onSearch?: (values: Record<string, any>) => void;
  /** 卡片取数成功后的回调（如统计总数、附带查询） */
  onLoaded?: (info: { rows: T[]; total: number }) => void;
  /** 视图切换后的回调（如按共享选中态回填勾选行） */
  onViewChange?: (mode: DualViewMode) => Promise<void> | void;
  /** 卡片取数失败提示 */
  onError?: (error: unknown) => void;
  /** 是否在挂载时加载卡片数据，默认 true */
  immediate?: boolean;
  /** 视图模式持久化的后缀；提供后按「mud:view-mode:{suffix}」存取 */
  persistKey?: string;
}

export interface DualViewListResult<T> {
  /** 当前视图模式 */
  viewMode: Ref<DualViewMode>;
  /** 卡片数据 */
  cardRows: Ref<T[]>;
  /** 卡片加载态 */
  cardLoading: Ref<boolean>;
  /** 卡片分页（total 为后端总数） */
  cardPage: { pageNum: number; pageSize: number; total: number };
  /** 最近一次提交的筛选条件 */
  currentValues: Ref<Record<string, any>>;
  /** 总页数，至少为 1 */
  totalPages: ComputedRef<number>;
  /** 按当前条件与页码加载卡片数据 */
  loadCards: () => Promise<void>;
  /** 列表刷新入口：表格走表格刷新，卡片走分页加载 */
  refresh: () => Promise<void>;
  /** 搜索表单提交 */
  handleSearchSubmit: (values?: Record<string, any>) => Promise<void>;
  /** 搜索表单重置 */
  handleSearchReset: () => Promise<void>;
  previousPage: () => void;
  nextPage: () => void;
}

/** 卡片每页默认条数：四列栅格下三行 */
const DEFAULT_PAGE_SIZE = 12;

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

/**
 * 双视图（卡片 / 表格）列表的取数与状态编排。
 *
 * 解决五个列表页各自重写一遍同一套逻辑：视图切换重取、筛选条件复用、
 * 末页删除后的空页回退、刷新分流（表格代理查询 vs 卡片分页请求）。
 * 纯状态机实现，不依赖 vxe-table 与任何 UI 组件，可直接单测。
 *
 * @param options 取数与表格侧回调
 */
export function useDualViewList<T extends Record<string, any>>(
  options: UseDualViewListOptions<T>,
): DualViewListResult<T> {
  const paged = options.paged !== false;

  const viewMode = ref<DualViewMode>(
    options.persistKey
      ? (readPersistedViewMode(options.persistKey) ?? 'card')
      : 'card',
  );
  const cardRows = ref([]) as Ref<T[]>;
  const cardLoading = ref(false);
  const cardPage = reactive({
    pageNum: 1,
    pageSize: options.pageSize ?? DEFAULT_PAGE_SIZE,
    total: 0,
  });
  /** 最近一次提交的筛选条件，卡片模式翻页时复用 */
  const currentValues = ref<Record<string, any>>({});
  /** 卡片取数代次：并发/连续翻页时只采纳最后一次响应，丢弃迟到结果 */
  let loadSeq = 0;
  let disposed = false;

  onScopeDispose(() => {
    // 卸载后作废进行中的请求，避免迟到响应写回已销毁组件的状态
    disposed = true;
    loadSeq += 1;
  });

  const totalPages = computed(() =>
    Math.max(1, Math.ceil(cardPage.total / cardPage.pageSize)),
  );

  async function loadCards(): Promise<void> {
    const seq = ++loadSeq;
    cardLoading.value = true;
    try {
      const page = { pageNum: cardPage.pageNum, pageSize: cardPage.pageSize };
      const query = options.buildQuery
        ? options.buildQuery(currentValues.value, page)
        : { ...currentValues.value, ...page };
      const result = await options.fetch(query);
      if (disposed || seq !== loadSeq) {
        return;
      }
      cardRows.value = result?.rows ?? [];
      cardPage.total = paged
        ? Number(result?.total ?? 0)
        : cardRows.value.length;
      options.onLoaded?.({ rows: cardRows.value, total: cardPage.total });
      // 删除末页最后一条时回退一页，避免停在空页；递归刷新由新的代次接管加载态
      if (paged && cardRows.value.length === 0 && cardPage.pageNum > 1) {
        cardPage.pageNum -= 1;
        await loadCards();
      }
    } catch (error) {
      if (disposed || seq !== loadSeq) {
        return;
      }
      options.onError?.(error);
    } finally {
      if (seq === loadSeq) {
        cardLoading.value = false;
      }
    }
  }

  async function refresh(): Promise<void> {
    if (viewMode.value === 'table' && options.table) {
      await options.table.refresh();
      return;
    }
    await loadCards();
  }

  async function handleSearchSubmit(
    values: Record<string, any> = {},
  ): Promise<void> {
    currentValues.value = values;
    options.onSearch?.(values);
    if (viewMode.value === 'table' && options.table) {
      await (options.table.search ?? options.table.refresh)(values);
      return;
    }
    cardPage.pageNum = 1;
    await loadCards();
  }

  async function handleSearchReset(): Promise<void> {
    await handleSearchSubmit({});
  }

  watch(viewMode, async (mode) => {
    if (options.persistKey) {
      persistViewMode(options.persistKey, mode);
    }
    await options.onViewChange?.(mode);
    if (mode === 'card') {
      await loadCards();
    }
  });

  if (options.immediate !== false) {
    onMounted(() => {
      // 记住上次是表格视图时无需预取卡片数据（切回卡片会经 watch 重取）
      if (viewMode.value === 'card') {
        void loadCards();
      }
    });
  }

  function previousPage(): void {
    if (cardPage.pageNum <= 1) {
      return;
    }
    cardPage.pageNum -= 1;
    void loadCards();
  }

  function nextPage(): void {
    if (cardPage.pageNum >= totalPages.value) {
      return;
    }
    cardPage.pageNum += 1;
    void loadCards();
  }

  return {
    cardLoading,
    cardPage,
    cardRows,
    currentValues,
    handleSearchReset,
    handleSearchSubmit,
    loadCards,
    nextPage,
    previousPage,
    refresh,
    totalPages,
    viewMode,
  };
}
