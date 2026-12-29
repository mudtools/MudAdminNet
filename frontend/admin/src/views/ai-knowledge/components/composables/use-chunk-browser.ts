import type { AiKnowledgeChunk } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import { ref, watch } from 'vue';

import { aiKnowledgeChunks } from '@/api/ai/knowledge';
import { useMudI18n } from '@mud/ui/locales';
import { message } from 'antdv-next';

export interface ChunkBrowserOptions {
  documentId: () => ID | null | undefined;
  focusChunkId: () => ID | null | undefined;
  focusKeyword: () => string | undefined;
  focusPage: () => null | number | undefined;
  knowledgeId: () => ID;
  open: () => boolean;
}

const PageSize = 20;

/**
 * 分段浏览与引用定位：请求令牌只接受最新响应；chunkId 失效时先关键词回退，
 * 仍无命中再按 PDF 页码筛选定位。
 */
export function useChunkBrowser(options: ChunkBrowserOptions) {
  const { t } = useMudI18n();
  const loading = ref(false);
  const error = ref('');
  const rows = ref<AiKnowledgeChunk[]>([]);
  const total = ref(0);
  const pageNum = ref(1);
  const pageSize = ref(PageSize);
  const keyword = ref('');
  /** 高亮的目标分段 id；null 表示普通浏览 */
  const highlightId = ref<ID | null>(null);
  /** 引用退化为页码定位时的页筛选（PDF 页码） */
  const pageFilter = ref<number | undefined>(undefined);

  /** 请求令牌：搜索/翻页/定位/关闭时只接受最新一次响应，过期响应直接丢弃 */
  let requestSeq = 0;

  async function runLoad(token: number): Promise<boolean> {
    const documentId = options.documentId();
    if (!documentId) {
      rows.value = [];
      total.value = 0;
      return false;
    }
    try {
      const result = await aiKnowledgeChunks(
        options.knowledgeId(),
        documentId,
        {
          keyword: keyword.value.trim() || undefined,
          ...(pageFilter.value ? { pageNumber: pageFilter.value } : {}),
          pageNum: pageNum.value,
          pageSize: pageSize.value,
        },
      );
      if (token !== requestSeq || !options.open()) {
        return false;
      }
      rows.value = result.rows;
      total.value = result.total;
      error.value = '';
      return true;
    } catch (caught) {
      if (token !== requestSeq || !options.open()) {
        return false;
      }
      error.value =
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.chunksLoadFailed');
      return false;
    }
  }

  async function load() {
    const token = ++requestSeq;
    loading.value = true;
    try {
      await runLoad(token);
    } finally {
      if (token === requestSeq) {
        loading.value = false;
      }
    }
  }

  /**
   * 引用定位：先用 chunkId 精确取目标分段拿到 chunkNo，据此估算所在页并加载上下文；
   * 若页码估算未命中（chunkNo 非连续等），兜底只展示该目标段。最后高亮目标行。
   */
  async function locate(focusId: ID) {
    const documentId = options.documentId();
    if (!documentId) {
      return;
    }
    const token = ++requestSeq;
    loading.value = true;
    try {
      const located = await aiKnowledgeChunks(
        options.knowledgeId(),
        documentId,
        { chunkId: focusId, pageNum: 1, pageSize: 1 },
      );
      if (token !== requestSeq || !options.open()) {
        return;
      }
      const target = located.rows[0];
      if (!target) {
        await fallbackLocate(token);
        return;
      }
      keyword.value = '';
      pageFilter.value = undefined;
      pageNum.value = Math.max(1, Math.ceil(target.chunkNo / pageSize.value));
      await runLoad(token);
      if (token !== requestSeq || !options.open()) {
        return;
      }
      if (!rows.value.some((row) => String(row.id) === String(focusId))) {
        rows.value = [target];
        total.value = 1;
      }
      highlightId.value = focusId;
      error.value = '';
    } catch (caught) {
      if (token !== requestSeq || !options.open()) {
        return;
      }
      error.value =
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.chunksLoadFailed');
      await runLoad(token);
    } finally {
      if (token === requestSeq) {
        loading.value = false;
      }
    }
  }

  /** chunkId 已失效时按引用片段关键词回退搜索，无命中再按页码筛选回退 */
  async function fallbackLocate(token: number) {
    const fallback = options.focusKeyword()?.trim();
    const fallbackPage = options.focusPage();
    const documentId = options.documentId();
    if (!documentId) {
      await runLoad(token);
      return;
    }
    if (fallback) {
      keyword.value = fallback;
      pageNum.value = 1;
      pageFilter.value = undefined;
      highlightId.value = null;
      await runLoad(token);
      if (token !== requestSeq || !options.open()) {
        return;
      }
      if (rows.value.length > 0) {
        message.info(t('pages.ai.knowledge.locateFallbackHint'));
        return;
      }
    }
    if (fallbackPage && fallbackPage > 0) {
      keyword.value = '';
      pageNum.value = 1;
      pageFilter.value = fallbackPage;
      highlightId.value = null;
      await runLoad(token);
      if (token !== requestSeq || !options.open()) {
        return;
      }
      if (rows.value.length > 0) {
        message.info(t('pages.ai.knowledge.locateFallbackHint'));
        return;
      }
      message.info(t('pages.ai.knowledge.locateMissing'));
      return;
    }
    if (!fallback) {
      await runLoad(token);
      return;
    }
    message.info(t('pages.ai.knowledge.locateMissing'));
  }

  function handleSearch() {
    pageNum.value = 1;
    pageFilter.value = undefined;
    highlightId.value = null;
    void load();
  }

  function handleReset() {
    keyword.value = '';
    pageNum.value = 1;
    pageFilter.value = undefined;
    highlightId.value = null;
    void load();
  }

  /** 清除定位、回到普通全量浏览 */
  function clearLocate() {
    highlightId.value = null;
    pageNum.value = 1;
    pageFilter.value = undefined;
    void load();
  }

  watch(
    [options.open, options.documentId, options.focusChunkId],
    ([open]) => {
      if (!open) {
        requestSeq += 1;
        loading.value = false;
        rows.value = [];
        total.value = 0;
        keyword.value = '';
        pageNum.value = 1;
        pageSize.value = PageSize;
        error.value = '';
        highlightId.value = null;
        pageFilter.value = undefined;
        return;
      }
      pageFilter.value = undefined;
      const focusId = options.focusChunkId();
      if (focusId) {
        void locate(focusId);
      } else {
        void load();
      }
    },
    { immediate: true },
  );

  return {
    clearLocate,
    error,
    handleReset,
    handleSearch,
    highlightId,
    keyword,
    load,
    loading,
    pageNum,
    pageSize,
    rows,
    total,
  };
}
