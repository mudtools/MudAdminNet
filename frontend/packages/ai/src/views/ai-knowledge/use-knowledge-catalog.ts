import type { ID } from '@mud/contracts';
import type { AiKnowledgeCatalogItem } from '@mud/contracts/ai';
import type { AiKnowledgeApi } from '@mud/core/ai';

import { computed, getCurrentScope, onScopeDispose, ref } from 'vue';

import { errorMessage, sameId } from './helpers';

/** 目录页大小（与后端默认值一致） */
const PAGE_SIZE = 20;
/** 搜索防抖：连续输入只在停顿后发一次请求 */
const SEARCH_DEBOUNCE_MS = 300;

export interface KnowledgeCatalogProps {
  /** 是否具备浏览能力（`ai:knowledge:apply`）；false 时不发必然 403 的请求 */
  canBrowse?: boolean;
  /** 引用回跳目标知识库：加载后优先选中该项 */
  focusKnowledgeId?: ID | null;
}

export interface KnowledgeCatalogOptions {
  /** 搜索/回车触发整页重载（由壳传入，保证联动详情与文档列表） */
  reload: () => Promise<void>;
}

/**
 * 知识库目录状态：分页加载、搜索防抖、引用目标库补位与选中项。
 * 返回当前应选中的目标项，由壳交给文档组合式函数完成详情与列表加载。
 */
export function useKnowledgeCatalog(
  api: AiKnowledgeApi,
  props: KnowledgeCatalogProps,
  options: KnowledgeCatalogOptions,
) {
  const keyword = ref('');
  /** 上次生效的搜索词：用于区分「没有可用知识库」与「搜索无结果」 */
  const appliedKeyword = ref('');
  const loading = ref(false);
  const loadError = ref('');
  const items = ref<AiKnowledgeCatalogItem[]>([]);
  const total = ref(0);
  const pageNum = ref(1);
  const selectedId = ref<ID | null>(null);

  /** 列表加载自增序号：丢弃过期响应，避免快速切换时旧结果覆盖新结果 */
  let listSeq = 0;
  let searchTimer: ReturnType<typeof setTimeout> | undefined;

  function clearSearchTimer() {
    if (searchTimer) {
      clearTimeout(searchTimer);
      searchTimer = undefined;
    }
  }

  if (getCurrentScope()) {
    onScopeDispose(clearSearchTimer);
  }

  /** 右侧占位文案：知识库列表为空时不再提示「请选择左侧知识库」 */
  const placeholderText = computed(() => {
    if (loadError.value) {
      return '知识库列表加载失败';
    }
    if (items.value.length > 0) {
      return '请选择左侧知识库';
    }
    return appliedKeyword.value ? '没有匹配的知识库' : '暂无可浏览的知识库';
  });

  /**
   * 深链目标库不在首页时补一条占位项：
   * 目录只按更新时间分页，目标库可能排在后面的页，不能因此丢失定位。
   */
  async function ensureFocusItem(seq: number) {
    const focusId = props.focusKnowledgeId;
    if (
      focusId === null ||
      focusId === undefined ||
      items.value.some((item) => sameId(item.id, focusId))
    ) {
      return;
    }
    try {
      const found = await api.detail(focusId);
      if (seq !== listSeq || !found) {
        return;
      }
      items.value = [
        {
          id: found.id,
          code: found.code,
          name: found.name,
          description: found.description,
          documentCount: found.documentCount,
          readyDocumentCount: found.readyDocumentCount,
          canRead: found.canRead,
          updateTime: found.updateTime,
        },
        ...items.value,
      ];
    } catch {
      // 目标库不可见（无权限/已删除）：不注入，保持列表原样
    }
  }

  /**
   * 重载目录首页：成功返回应选中的目标项（引用目标 > 当前选中 > 首项）；
   * 返回 null 表示无目标或加载失败（调用方应重置详情）；返回 undefined 表示过期响应
   * （调用方不得触碰当前详情）。
   */
  async function load(): Promise<AiKnowledgeCatalogItem | null | undefined> {
    if (!props.canBrowse) {
      return null;
    }
    const seq = ++listSeq;
    loading.value = true;
    loadError.value = '';
    try {
      const result = await api.list(
        { pageNum: 1, pageSize: PAGE_SIZE },
        keyword.value.trim() || null,
      );
      if (seq !== listSeq) {
        return undefined;
      }
      items.value = result.rows;
      total.value = result.total;
      pageNum.value = 1;
      appliedKeyword.value = keyword.value.trim();
      await ensureFocusItem(seq);
      if (seq !== listSeq) {
        return undefined;
      }
      const target =
        items.value.find((item) => sameId(item.id, props.focusKnowledgeId)) ??
        items.value.find((item) => sameId(item.id, selectedId.value)) ??
        items.value[0];
      if (target) {
        return target;
      }
      selectedId.value = null;
      return null;
    } catch (error) {
      if (seq !== listSeq) {
        return undefined;
      }
      items.value = [];
      total.value = 0;
      loadError.value = errorMessage(error, '知识库列表加载失败');
      selectedId.value = null;
      return null;
    } finally {
      if (seq === listSeq) {
        loading.value = false;
      }
    }
  }

  /** 目录分页：追加下一页并按 id 去重（新库插入不会造成重复项） */
  async function loadMore() {
    if (loading.value || items.value.length >= total.value) {
      return;
    }
    const seq = listSeq;
    loading.value = true;
    try {
      const next = pageNum.value + 1;
      const result = await api.list(
        { pageNum: next, pageSize: PAGE_SIZE },
        appliedKeyword.value || null,
      );
      if (seq !== listSeq) {
        return;
      }
      const seen = new Set(items.value.map((item) => String(item.id)));
      items.value = [
        ...items.value,
        ...result.rows.filter((item) => !seen.has(String(item.id))),
      ];
      total.value = result.total;
      pageNum.value = next;
    } catch (error) {
      if (seq === listSeq) {
        loadError.value = errorMessage(error, '知识库列表加载失败');
      }
    } finally {
      if (seq === listSeq) {
        loading.value = false;
      }
    }
  }

  /** 搜索防抖：输入停顿后再发请求；清空立即重置；回车立即生效 */
  function scheduleSearch() {
    clearSearchTimer();
    searchTimer = setTimeout(() => {
      searchTimer = undefined;
      void options.reload();
    }, SEARCH_DEBOUNCE_MS);
  }

  function handleKeywordInput(value: string) {
    keyword.value = value;
    if (!value.trim()) {
      clearSearchTimer();
      void options.reload();
      return;
    }
    scheduleSearch();
  }

  function handleSearchEnter() {
    clearSearchTimer();
    void options.reload();
  }

  return {
    appliedKeyword,
    handleKeywordInput,
    handleSearchEnter,
    items,
    keyword,
    load,
    loadError,
    loading,
    loadMore,
    placeholderText,
    selectedId,
    total,
  };
}
