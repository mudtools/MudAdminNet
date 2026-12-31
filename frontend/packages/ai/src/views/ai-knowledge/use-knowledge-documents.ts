import type { ID } from '@mud/contracts';
import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';
import type { AiKnowledgeApi } from '@mud/core/ai';

import type { Ref } from 'vue';

import { computed, ref } from 'vue';

import { message } from 'antdv-next';

import { errorMessage, sameId } from './helpers';

/** 文档页大小与后端默认值一致 */
const DOCUMENT_PAGE_SIZE = 50;
/** 引用定位最多翻多少页，避免目标不在当前库时无界请求 */
const FOCUS_MAX_PAGES = 10;

export interface KnowledgeDocumentsProps {
  /** 行级下载能力；缺省视为不可下载 */
  canDownload?: (document: AiKnowledgeCatalogDocument) => boolean;
  /** 原文下载；缺省不展示下载入口 */
  downloadDocument?: (document: AiKnowledgeCatalogDocument) => Promise<void>;
  /** 引用回跳目标文档：选中知识库后翻到所在页并高亮 */
  focusDocumentId?: ID | null;
  /** 引用回跳目标知识库：仅在该库下才按文档定位翻页 */
  focusKnowledgeId?: ID | null;
}

/**
 * 知识库详情与文档列表：选中库联动加载、分页与重试、引用文档定位、
 * 原文下载状态机（失败提示不中断后续点击）。
 */
export function useKnowledgeDocuments(
  api: AiKnowledgeApi,
  props: KnowledgeDocumentsProps,
  selectedId: Ref<ID | null>,
) {
  const detail = ref<AiKnowledgeCatalogDetail | null>(null);
  const documents = ref<AiKnowledgeCatalogDocument[]>([]);
  const documentTotal = ref(0);
  const documentPage = ref(1);
  const documentsLoading = ref(false);
  const documentsError = ref('');
  const detailLoading = ref(false);
  const detailError = ref('');
  const downloadingId = ref<ID | null>(null);
  /** 引用回跳命中的文档：翻到所在页并高亮 */
  const highlightDocumentId = ref<ID | null>(null);

  /** 详情与文档加载自增序号：丢弃过期响应 */
  let detailSeq = 0;

  /** 服务端逐库裁决：未授予原文读取的知识库即使有权限码也不可下载 */
  const downloadReady = computed(
    () => Boolean(props.downloadDocument) && detail.value?.canRead !== false,
  );

  function resetDetail() {
    detailSeq += 1;
    detail.value = null;
    documents.value = [];
    documentTotal.value = 0;
    documentPage.value = 1;
    documentsError.value = '';
    detailError.value = '';
    detailLoading.value = false;
    documentsLoading.value = false;
    highlightDocumentId.value = null;
  }

  /**
   * 在文档分页里定位目标文档：首页没有就继续翻，
   * 页数上限防止目标不在此库时无界请求；未命中不高亮。
   */
  async function findDocumentPage(
    knowledgeId: ID,
    documentId: ID,
    seq: number,
  ) {
    const first = await api.documents(knowledgeId, {
      pageNum: 1,
      pageSize: DOCUMENT_PAGE_SIZE,
    });
    if (seq !== detailSeq) {
      return { page: 1, result: first };
    }
    if (first.rows.some((item) => sameId(item.id, documentId))) {
      highlightDocumentId.value = documentId;
      return { page: 1, result: first };
    }
    const maxPage = Math.min(
      Math.ceil(first.total / DOCUMENT_PAGE_SIZE),
      FOCUS_MAX_PAGES,
    );
    for (let page = 2; page <= maxPage; page += 1) {
      const next = await api.documents(knowledgeId, {
        pageNum: page,
        pageSize: DOCUMENT_PAGE_SIZE,
      });
      if (seq !== detailSeq) {
        return { page: 1, result: first };
      }
      if (next.rows.some((item) => sameId(item.id, documentId))) {
        highlightDocumentId.value = documentId;
        return { page, result: next };
      }
    }
    highlightDocumentId.value = null;
    return { page: 1, result: first };
  }

  async function fetchDocuments(seq: number, knowledgeId: ID, page: number) {
    const focus = props.focusDocumentId;
    const useFocus =
      page === 1 &&
      focus !== null &&
      focus !== undefined &&
      (!props.focusKnowledgeId || sameId(props.focusKnowledgeId, knowledgeId));
    const found = useFocus
      ? await findDocumentPage(knowledgeId, focus, seq)
      : {
          page,
          result: await api.documents(knowledgeId, {
            pageNum: page,
            pageSize: DOCUMENT_PAGE_SIZE,
          }),
        };
    if (seq !== detailSeq) {
      return;
    }
    if (!useFocus) {
      highlightDocumentId.value = null;
    }
    documents.value = found.result.rows;
    documentTotal.value = found.result.total;
    documentPage.value = found.page;
  }

  async function select(item: AiKnowledgeCatalogItem, force = false) {
    // 重复点击当前项不再请求
    if (
      !force &&
      sameId(item.id, selectedId.value) &&
      detail.value &&
      !detailError.value
    ) {
      return;
    }
    selectedId.value = item.id;
    const seq = ++detailSeq;
    detailLoading.value = true;
    documentsLoading.value = true;
    detailError.value = '';
    documentsError.value = '';
    detail.value = null;
    documents.value = [];
    documentTotal.value = 0;
    documentPage.value = 1;
    highlightDocumentId.value = null;
    try {
      const nextDetail = await api.detail(item.id);
      if (seq !== detailSeq) {
        return;
      }
      if (!nextDetail) {
        throw new Error('知识库不可用或无权访问');
      }
      detail.value = nextDetail;
      await fetchDocuments(seq, item.id, 1);
    } catch (error) {
      if (seq !== detailSeq) {
        return;
      }
      detailError.value = errorMessage(error, '知识库详情加载失败');
    } finally {
      if (seq === detailSeq) {
        detailLoading.value = false;
        documentsLoading.value = false;
      }
    }
  }

  /** 翻页与重试共用的加载：只换文档页，不清空已加载的详情 */
  async function loadDocumentPage(page: number) {
    const knowledgeId = selectedId.value;
    if (knowledgeId === null) {
      return;
    }
    const seq = ++detailSeq;
    documentsLoading.value = true;
    documentsError.value = '';
    try {
      await fetchDocuments(seq, knowledgeId, page);
    } catch (error) {
      if (seq === detailSeq) {
        documentsError.value = errorMessage(error, '文档列表加载失败');
      }
    } finally {
      if (seq === detailSeq) {
        documentsLoading.value = false;
      }
    }
  }

  async function handleTableChange(next: { current?: number }) {
    const page = next.current ?? 1;
    if (
      selectedId.value === null ||
      page === documentPage.value ||
      documentsLoading.value
    ) {
      return;
    }
    await loadDocumentPage(page);
  }

  /** 文档区失败重试：当前页不变，不受「同页不重复加载」判定限制 */
  function retryDocuments() {
    void loadDocumentPage(documentPage.value);
  }

  async function download(document: AiKnowledgeCatalogDocument) {
    if (!props.downloadDocument || downloadingId.value !== null) {
      return;
    }
    downloadingId.value = document.id;
    try {
      await props.downloadDocument(document);
    } catch (error) {
      message.error(errorMessage(error, '文档下载失败'));
    } finally {
      downloadingId.value = null;
    }
  }

  return {
    detail,
    detailError,
    detailLoading,
    documentPage,
    documents,
    documentsError,
    documentsLoading,
    documentTotal,
    download,
    downloadReady,
    downloadingId,
    handleTableChange,
    highlightDocumentId,
    loadDocumentPage,
    resetDetail,
    retryDocuments,
    select,
  };
}
