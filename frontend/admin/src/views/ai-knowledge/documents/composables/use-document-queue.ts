import type {
  AiKnowledgeDocumentStatus,
  AiKnowledgeOcrMode,
  AiKnowledgeOpsDocument,
  AiKnowledgePreviewTarget,
  AiKnowledgeVectorSyncStatus,
} from '@/api/ai/knowledge/model';

import { computed, reactive, ref, watch } from 'vue';

import {
  aiKnowledgeCancelIndex,
  aiKnowledgeOpsDocuments,
  aiKnowledgePreviewTargets,
  aiKnowledgeRemoveDocument,
  aiKnowledgeReprocess,
} from '@/api/ai/knowledge';
import { getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';
import { useMudI18n } from '@mud/ui/locales';
import { message, Modal } from 'antdv-next';

import { isReprocessableStatus } from '../../utils/helpers';
import {
  BatchOcrModeDefault,
  MaxBatchSize,
  useDocumentBatchActions,
} from './use-document-batch-actions';
import { useQueuePolling } from './use-queue-polling';

const DefaultPageSize = 20;

export interface DocumentQueueDeps {
  hasRemoveAccess: boolean;
  hasReprocessAccess: boolean;
  /** 队列刷新后同步顶部计数；由页面注入汇总加载函数 */
  refreshSummary: () => unknown;
}

/** 跨库文档队列：查询条件、列表加载与行操作，批量操作委托独立组合式函数 */
export function useDocumentQueue(deps: DocumentQueueDeps) {
  const { t } = useMudI18n();
  const { hasRemoveAccess, hasReprocessAccess, refreshSummary } = deps;

  /** 批量重跑的档位候选取自解析档位字典 */
  const ocrModeOptions = getDictOptions(DictEnum.AI_KNOWLEDGE_OCR_MODE);

  const loading = ref(false);
  const rows = ref<AiKnowledgeOpsDocument[]>([]);
  const knowledgeOptions = ref<AiKnowledgePreviewTarget[]>([]);
  const selectedRowKeys = ref<string[]>([]);
  const pager = reactive({
    pageNum: 1,
    pageSize: DefaultPageSize,
    total: 0,
  });
  /** 文档队列查询条件：由标准搜索表单收集并提交，提交后写回该对象再拉取列表。 */
  const docQuery = reactive({
    keyword: '',
    knowledgeId: undefined as number | undefined,
    status: undefined as AiKnowledgeDocumentStatus | undefined,
    vectorSyncStatus: undefined as AiKnowledgeVectorSyncStatus | undefined,
    ocrMode: undefined as AiKnowledgeOcrMode | undefined,
    ocrFailureKind: undefined as string | undefined,
    onlyFailed: false,
    onlyUnreadable: false,
  });

  const batchOcrMode = ref<string>(BatchOcrModeDefault);
  const batchSubmitting = ref(false);
  const batchResult = reactive({
    failures: [] as { documentId: string; reason: string }[],
    open: false,
    succeeded: 0,
    title: '',
  });

  const batchOcrModeOptions = computed(() => [
    {
      label: t('pages.ai.knowledge.opsOcrModeDefault'),
      value: BatchOcrModeDefault,
    },
    ...ocrModeOptions.map((option) => ({
      label: t(option.label),
      // 统一收敛成字符串，避免与只接受字符串值的下拉契约冲突
      value: String(option.value),
    })),
  ]);

  const polling = useQueuePolling(
    () => Promise.all([loadDocuments(), refreshSummary()]),
    () =>
      rows.value.some(
        (row) =>
          row.status === 'Processing' ||
          row.status === 'Pending' ||
          row.vectorSyncStatus === 'Syncing',
      ),
  );

  /** 列表请求令牌：连续筛选/翻页/轮询时只接受最新一次响应 */
  let loadToken = 0;

  async function loadDocuments() {
    const token = ++loadToken;
    loading.value = true;
    try {
      const result = await aiKnowledgeOpsDocuments({
        keyword: docQuery.keyword?.trim() || undefined,
        knowledgeId: docQuery.knowledgeId,
        ocrMode: docQuery.ocrMode,
        ocrFailureKind: docQuery.ocrFailureKind,
        onlyFailed: docQuery.onlyFailed,
        onlyUnreadable: docQuery.onlyUnreadable,
        pageNum: pager.pageNum,
        pageSize: pager.pageSize,
        status: docQuery.status,
        vectorSyncStatus: docQuery.vectorSyncStatus,
      });
      if (token !== loadToken) {
        return;
      }
      rows.value = result.rows ?? [];
      pager.total = Number(result.total ?? 0);
      polling.refreshPollingState();
    } catch (caught) {
      if (token !== loadToken) {
        return;
      }
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.opsDocsLoadFailed'),
      );
    } finally {
      if (token === loadToken) {
        loading.value = false;
      }
    }
  }

  async function loadKnowledgeOptions() {
    try {
      knowledgeOptions.value = await aiKnowledgePreviewTargets();
    } catch {
      knowledgeOptions.value = [];
    }
  }

  /** 提交标准搜索表单：写回查询条件并回到第一页重新拉取。 */
  function handleDocumentSearch(values: Record<string, unknown>) {
    Object.assign(docQuery, values);
    // 标准搜索表单清空关键词时会提交 undefined，归一化为空串，保持 keyword 恒为字符串
    docQuery.keyword = typeof values.keyword === 'string' ? values.keyword : '';
    pager.pageNum = 1;
    void loadDocuments();
  }

  /** 清空标准搜索表单：查询条件复位后重新拉取。 */
  function handleDocumentReset() {
    Object.assign(docQuery, {
      keyword: '',
      knowledgeId: undefined,
      status: undefined,
      vectorSyncStatus: undefined,
      ocrMode: undefined,
      ocrFailureKind: undefined,
      onlyFailed: false,
      onlyUnreadable: false,
    });
    pager.pageNum = 1;
    void loadDocuments();
  }

  /** 工具栏开关（仅看失败 / 仅看有不可读页）勾选后即时生效。 */
  watch([() => docQuery.onlyFailed, () => docQuery.onlyUnreadable], () => {
    pager.pageNum = 1;
    void loadDocuments();
  });

  /** 与单库列表一致：处理中/待处理交给后台，不重复提交 */
  function canReprocess(row: AiKnowledgeOpsDocument): boolean {
    return (
      hasReprocessAccess &&
      row.canReprocess &&
      isReprocessableStatus(row.status)
    );
  }

  function canCancel(row: AiKnowledgeOpsDocument): boolean {
    return (
      hasReprocessAccess && row.canReprocess && row.status === 'Processing'
    );
  }

  function canRemove(row: AiKnowledgeOpsDocument): boolean {
    return hasRemoveAccess && row.canRemove;
  }

  async function handleReprocess(
    row: AiKnowledgeOpsDocument,
    mode?: AiKnowledgeOcrMode,
  ) {
    if (!canReprocess(row)) {
      return;
    }
    try {
      await aiKnowledgeReprocess(String(row.knowledgeId), row.id, mode);
      message.success(t('pages.ai.knowledge.reprocessSubmitted'));
      await Promise.all([loadDocuments(), refreshSummary()]);
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.opsReprocessFailed'),
      );
    }
  }

  function confirmReprocess(
    row: AiKnowledgeOpsDocument,
    mode?: AiKnowledgeOcrMode,
  ) {
    const content = mode
      ? t('pages.ai.knowledge.enhancedReprocessConfirm')
      : t('pages.ai.knowledge.reprocessConfirm');
    Modal.confirm({
      content,
      okText: t('pages.ai.knowledge.confirmModify'),
      title: t('pages.ai.knowledge.reprocessAction'),
      onOk: () => handleReprocess(row, mode),
    });
  }

  async function handleCancel(row: AiKnowledgeOpsDocument) {
    if (!canCancel(row)) {
      return;
    }
    try {
      await aiKnowledgeCancelIndex(String(row.knowledgeId), row.id);
      message.success(t('pages.ai.knowledge.cancelIndexSubmitted'));
      await Promise.all([loadDocuments(), refreshSummary()]);
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.opsCancelFailed'),
      );
    }
  }

  function confirmRemove(row: AiKnowledgeOpsDocument) {
    if (!canRemove(row)) {
      return;
    }
    Modal.confirm({
      content: t('pages.ai.knowledge.removeDocConfirm'),
      okButtonProps: { danger: true },
      onOk: async () => {
        try {
          await aiKnowledgeRemoveDocument(String(row.knowledgeId), row.id);
          message.success(t('pages.ai.knowledge.removedMessage'));
          await Promise.all([loadDocuments(), refreshSummary()]);
        } catch (caught) {
          message.error(
            caught instanceof Error
              ? caught.message
              : t('pages.ai.knowledge.opsRemoveFailed'),
          );
        }
      },
    });
  }

  function handleTableChange(pagination: {
    current?: number;
    pageSize?: number;
  }) {
    const pageNum = pagination.current ?? pager.pageNum;
    const pageSize = pagination.pageSize ?? pager.pageSize;
    if (pageNum === pager.pageNum && pageSize === pager.pageSize) {
      return;
    }
    pager.pageNum = pageNum;
    pager.pageSize = pageSize;
    selectedRowKeys.value = [];
    void loadDocuments();
  }

  /** 单次批量上限：与后端守卫一致，超出即截断并提示。 */
  function handleSelectionChange(keys: (number | string)[]) {
    const normalized = keys.map(String);
    if (normalized.length > MaxBatchSize) {
      message.warning(
        t('pages.ai.knowledge.opsBatchLimit', { max: MaxBatchSize }),
      );
      selectedRowKeys.value = normalized.slice(0, MaxBatchSize);
      return;
    }
    selectedRowKeys.value = normalized;
  }

  const batchActions = useDocumentBatchActions({
    batchOcrMode,
    batchResult,
    batchSubmitting,
    canReprocess,
    canRemove,
    reloadAfterSubmit: () => Promise.all([loadDocuments(), refreshSummary()]),
    rows,
    selectedRowKeys,
  });

  return {
    batchOcrMode,
    batchOcrModeOptions,
    batchResult,
    batchSubmitting,
    canCancel,
    canRemove,
    canReprocess,
    disposePolling: polling.dispose,
    docQuery,
    handleCancel,
    handleDocumentReset,
    handleDocumentSearch,
    handleSelectionChange,
    handleTableChange,
    handleVisibilityChange: polling.handleVisibilityChange,
    knowledgeOptions,
    loading,
    loadDocuments,
    loadKnowledgeOptions,
    pager,
    pollingRefresh: polling.refreshPollingState,
    rows,
    selectedRowKeys,
    confirmRemove,
    confirmReprocess,
    ...batchActions,
  };
}

export type DocumentQueue = ReturnType<typeof useDocumentQueue>;
