import type {
  SelectorGroup,
  SelectorItem,
  SelectorMode,
  SelectorQuery,
  SelectorSource,
  SelectorSourceState,
  SelectorStoreOptions,
} from './types.js';

import { computed, reactive, ref, shallowRef } from 'vue';

import { cacheItems, readCachedItem } from './cache.js';
import { hydrateSelectorItems } from './hydrate.js';
import { defaultShouldDegrade, messageOf, uniqueKeys } from './shared.js';

const DEFAULT_PAGE_SIZE = 20;
const DEFAULT_DEBOUNCE_MS = 300;

export interface SelectorStoreConfig extends SelectorStoreOptions {
  source: SelectorSource;
}

/**
 * 选择器唯一状态源。
 *
 * 职责边界（有意收在一个 store 里，而不是拆成 query/selection/hydration 三份）：
 * - 查询：关键词防抖、分页、请求序号丢弃过期响应、loading/error；
 * - 选择：按 key 维护跨页集合，单选取代、多选上限；
 * - 水合：缺什么补什么（实现见 `hydrate.ts`，与只读回显共用）；
 * - 降级：静态 `available()` 与运行期 403 探测，命中后不再发起请求。
 *
 * 拆成多个组合式函数时三处各要一份缓存与失效策略，实测必然漂移，
 * 因此这里只保留「一个 store + 一份缓存（见 `cache.ts`）」。
 */
export function createSelectorStore(config: SelectorStoreConfig) {
  const { source } = config;
  const pageSize = config.pageSize ?? DEFAULT_PAGE_SIZE;
  const debounceMs = config.debounceMs ?? DEFAULT_DEBOUNCE_MS;
  const mode: SelectorMode = config.mode ?? 'multiple';
  const maxSelect = config.maxSelect ?? 0;
  const shouldDegrade = config.shouldDegrade ?? defaultShouldDegrade;
  /** 追加模式（移动端触底加载）：翻页结果拼到列表尾部，而不只是当前页。 */
  const append = config.append ?? false;

  const rows = shallowRef<SelectorItem[]>([]);
  const total = ref(0);
  const pageNum = ref(1);
  const loading = ref(false);
  const error = ref('');
  const keyword = ref('');
  const groupId = ref<string>();
  const status = ref<string | undefined>(config.defaultStatus || undefined);
  const groups = shallowRef<SelectorGroup[]>();
  const groupsError = ref('');
  const groupsLoading = ref(false);
  const selectedKeys = ref<string[]>([]);
  /** 已选/已查询对象；`reactive(Map)` 让“补到名字”能驱动已选面板刷新 */
  const itemMap = reactive(new Map<string, SelectorItem>());
  const unresolvedKeys = reactive(new Set<string>());
  const sourceState = ref<SelectorSourceState>(
    source.available?.() === false ? 'degraded' : 'ready',
  );

  /** 请求序号：只有最后一次查询的结果会落到界面上 */
  let sequence = 0;
  let groupsSequence = 0;
  let debounceTimer: ReturnType<typeof setTimeout> | undefined;
  let limitNotified = false;

  const available = computed(() => sourceState.value === 'ready');
  const hasMore = computed(() => rows.value.length < total.value);
  const limitReached = computed(
    () => maxSelect > 0 && selectedKeys.value.length >= maxSelect,
  );
  const items = computed(() =>
    selectedKeys.value
      .map((key) => itemMap.get(key))
      .filter((item): item is SelectorItem => Boolean(item)),
  );
  /** 已选但还没拿到对象（等水合或水合失败）的 key */
  const pendingKeys = computed(() =>
    selectedKeys.value.filter((key) => !itemMap.has(key)),
  );

  /**
   * 写入对象缓存。
   *
   * `overwrite=false` 用于水合回显：列表页/当前页拿到的对象比回显接口更全，
   * 两者并发时以先到且信息更全的为准。
   */
  function remember(itemsToCache: readonly SelectorItem[], overwrite = true) {
    cacheItems(source.id, itemsToCache);
    for (const item of itemsToCache) {
      if (!item?.key) {
        continue;
      }
      if (!overwrite && itemMap.has(item.key)) {
        unresolvedKeys.delete(item.key);
        continue;
      }
      itemMap.set(item.key, item);
      unresolvedKeys.delete(item.key);
    }
  }

  function buildQuery(): SelectorQuery {
    return {
      allowKeys: config.allowKeys?.length ? config.allowKeys : undefined,
      excludeKeys: config.excludeKeys?.length ? config.excludeKeys : undefined,
      groupId: groupId.value,
      keyword: keyword.value.trim() || undefined,
      pageNum: pageNum.value,
      pageSize,
      status: status.value,
    };
  }

  /** 权限不足时统一降级：清空列表并停止后续请求，字段会退化为 ID 输入。 */
  function degrade() {
    groupsSequence += 1;
    sourceState.value = 'degraded';
    rows.value = [];
    total.value = 0;
    loading.value = false;
    error.value = '';
    groups.value = undefined;
    groupsLoading.value = false;
    groupsError.value = '';
  }

  async function search() {
    if (!available.value) {
      return;
    }
    clearTimeout(debounceTimer);
    debounceTimer = undefined;
    const current = ++sequence;
    loading.value = true;
    error.value = '';
    try {
      const page = await source.search(buildQuery());
      if (current !== sequence) {
        return;
      }
      rows.value =
        append && pageNum.value > 1
          ? [...rows.value, ...(page.rows ?? [])]
          : (page.rows ?? []);
      total.value = page.total ?? 0;
      remember(rows.value);
    } catch (caught) {
      if (current !== sequence) {
        return;
      }
      if (shouldDegrade(caught)) {
        degrade();
        return;
      }
      rows.value = [];
      total.value = 0;
      error.value = messageOf(caught);
    } finally {
      if (current === sequence) {
        loading.value = false;
      }
    }
  }

  /** 关键词输入：防抖后触发查询；翻页会重置到第 1 页。 */
  function setKeyword(value: string) {
    keyword.value = value;
    pageNum.value = 1;
    clearTimeout(debounceTimer);
    debounceTimer = setTimeout(() => void search(), debounceMs);
  }

  function setGroup(value?: string) {
    groupId.value = value;
    pageNum.value = 1;
    void search();
  }

  function setStatus(value?: string) {
    status.value = value || undefined;
    pageNum.value = 1;
    void search();
  }

  function setPage(value: number) {
    const next = Math.max(1, Math.trunc(value) || 1);
    if (next === pageNum.value) {
      return;
    }
    pageNum.value = next;
    void search();
  }

  function toggle(item: SelectorItem): boolean {
    if (!item?.key) {
      return false;
    }
    const key = item.key;
    if (mode === 'single') {
      selectedKeys.value = [key];
      remember([item]);
      return true;
    }
    if (selectedKeys.value.includes(key)) {
      remove(key);
      return true;
    }
    if (maxSelect > 0 && selectedKeys.value.length >= maxSelect) {
      if (!limitNotified) {
        limitNotified = true;
        config.onLimitReached?.();
      }
      return false;
    }
    selectedKeys.value = [...selectedKeys.value, key];
    remember([item]);
    return true;
  }

  function remove(key: string) {
    selectedKeys.value = selectedKeys.value.filter((item) => item !== key);
    if (maxSelect > 0 && selectedKeys.value.length < maxSelect) {
      limitNotified = false;
    }
  }

  function clear() {
    selectedKeys.value = [];
    limitNotified = false;
  }

  /** 用外部 key 覆盖已选（打开弹窗时回填）；已在缓存里的对象直接可用。 */
  function setSelected(
    keys: readonly string[],
    itemsHint?: readonly SelectorItem[],
  ) {
    const unique = uniqueKeys(keys);
    if (mode === 'single') {
      selectedKeys.value = unique.slice(0, 1);
    } else {
      selectedKeys.value = maxSelect > 0 ? unique.slice(0, maxSelect) : unique;
    }
    if (itemsHint?.length) {
      remember(itemsHint);
    }
    for (const key of selectedKeys.value) {
      if (itemMap.has(key)) {
        continue;
      }
      const cached = readCachedItem(source.id, key);
      if (cached) {
        itemMap.set(key, cached);
      }
    }
    limitNotified = maxSelect > 0 && selectedKeys.value.length >= maxSelect;
  }

  /** 补齐已选中缺少的名称；失败或数据源不支持解析时标记为未解析。 */
  async function resolveMissing(): Promise<void> {
    if (!available.value) {
      return;
    }
    const missing = pendingKeys.value.filter((key) => !unresolvedKeys.has(key));
    if (missing.length === 0) {
      return;
    }
    const result = await hydrateSelectorItems(source, missing, {
      batchSize: config.hydrationBatchSize,
      concurrency: config.hydrationConcurrency,
      onDegrade: degrade,
      shouldDegrade,
    });
    if (!available.value) {
      return;
    }
    remember(result.items, false);
    for (const key of result.missing) {
      unresolvedKeys.add(key);
    }
  }

  async function loadGroups(): Promise<void> {
    if (
      !available.value ||
      !source.groups ||
      source.capabilities?.group === false
    ) {
      return;
    }
    const current = ++groupsSequence;
    groupsLoading.value = true;
    groupsError.value = '';
    try {
      const loaded = await source.groups();
      if (current !== groupsSequence) {
        return;
      }
      groups.value = loaded;
    } catch (caught) {
      if (current !== groupsSequence) {
        return;
      }
      // 分组只是筛选辅助：失败时展示可重试提示，不阻塞候选列表查询
      groups.value = undefined;
      if (shouldDegrade(caught)) {
        degrade();
      } else {
        groupsError.value = messageOf(caught);
      }
    } finally {
      if (current === groupsSequence) {
        groupsLoading.value = false;
      }
    }
  }

  /** 打开弹窗时复位筛选与已选（已选由 `setSelected` 重新回填）。 */
  function reset() {
    sequence += 1;
    groupsSequence += 1;
    clearTimeout(debounceTimer);
    debounceTimer = undefined;
    rows.value = [];
    total.value = 0;
    pageNum.value = 1;
    keyword.value = '';
    groupId.value = undefined;
    status.value = config.defaultStatus || undefined;
    loading.value = false;
    error.value = '';
    groupsLoading.value = false;
    groupsError.value = '';
    unresolvedKeys.clear();
    limitNotified = false;
  }

  function destroy() {
    sequence += 1;
    groupsSequence += 1;
    clearTimeout(debounceTimer);
    debounceTimer = undefined;
  }

  if (config.initialKeys?.length) {
    setSelected(config.initialKeys);
  }

  return {
    available,
    clear,
    config: { maxSelect, mode, pageSize },
    destroy,
    error,
    groupId,
    groups,
    groupsError,
    groupsLoading,
    hasMore,
    /** 取已选/已缓存对象；未解析时返回 undefined，UI 用 key 占位 */
    itemOf: (key: string) => itemMap.get(key),
    isUnresolved: (key: string) => unresolvedKeys.has(key),
    items,
    keyword,
    limitReached,
    loadGroups,
    loading,
    pageNum,
    pendingKeys,
    remove,
    reset,
    resolveMissing,
    rows,
    search,
    selectedKeys,
    setGroup,
    setKeyword,
    setPage,
    setSelected,
    setStatus,
    sourceState,
    status,
    toggle,
    total,
  };
}

export type SelectorStore = ReturnType<typeof createSelectorStore>;
