import type {
  AiKnowledgeOcrMode,
  AiKnowledgeOpsDocument,
} from '@/api/ai/knowledge/model';

import type { ComputedRef, Ref } from 'vue';

import { computed } from 'vue';

import {
  aiKnowledgeCrossBatchRemove,
  aiKnowledgeCrossBatchReprocess,
} from '@/api/ai/knowledge';
import { useI18n } from '@mud/ui/locales';
import { message, Modal } from 'antdv-next';

/** 单次批量重跑上限，与后端 AiKnowledgeBatchGuards.MaxBatchSize 对齐。 */
export const MaxBatchSize = 100;

/**
 * 「库默认」用显式哨兵值，避免用空值表达语义（用户无法区分「未选」与「选了库默认」）。
 */
export const BatchOcrModeDefault = 'LibraryDefault';

type Translate = (key: string, params?: Record<string, unknown>) => string;

export interface DocumentBatchActionsDeps {
  batchOcrMode: Ref<string>;
  batchResult: {
    failures: { documentId: string; reason: string }[];
    open: boolean;
    succeeded: number;
    title: string;
  };
  batchSubmitting: Ref<boolean>;
  canReprocess: (row: AiKnowledgeOpsDocument) => boolean;
  canRemove: (row: AiKnowledgeOpsDocument) => boolean;
  /** 提交成功后刷新队列与顶部计数 */
  reloadAfterSubmit: () => Promise<unknown> | void;
  rows: Ref<AiKnowledgeOpsDocument[]>;
  selectedRowKeys: Ref<string[]>;
}

/** 跨库批量重跑 / 删除：仅提交具备能力位的行，忽略项明确提示 */
export function useDocumentBatchActions(deps: DocumentBatchActionsDeps) {
  const { t } = useI18n() as unknown as { t: Translate };
  const {
    batchOcrMode,
    batchResult,
    batchSubmitting,
    canReprocess,
    canRemove,
    reloadAfterSubmit,
    rows,
    selectedRowKeys,
  } = deps;

  /** 仅允许勾选当前可重跑的行；不可重跑行在提交前剔除并提示。 */
  const batchTargets: ComputedRef<AiKnowledgeOpsDocument[]> = computed(() =>
    rows.value.filter(
      (row) =>
        selectedRowKeys.value.includes(String(row.id)) && canReprocess(row),
    ),
  );

  /** 跨库批量删除：仅提交具备删除能力位的行。 */
  const batchRemoveTargets: ComputedRef<AiKnowledgeOpsDocument[]> = computed(
    () =>
      rows.value.filter(
        (row) =>
          selectedRowKeys.value.includes(String(row.id)) && canRemove(row),
      ),
  );

  function showBatchResult(
    succeeded: number,
    failures: { documentId: string; reason: string }[],
    titleKey: string,
  ) {
    batchResult.succeeded = succeeded;
    batchResult.failures = failures;
    batchResult.title = t(titleKey);
    batchResult.open = true;
    selectedRowKeys.value = [];
  }

  function confirmBatchReprocess() {
    if (batchTargets.value.length === 0) {
      message.warning(t('pages.ai.knowledge.opsBatchEmpty'));
      return;
    }
    Modal.confirm({
      content: t('pages.ai.knowledge.opsBatchConfirmContent', {
        count: batchTargets.value.length,
      }),
      okText: t('pages.ai.knowledge.confirmModify'),
      title: t('pages.ai.knowledge.opsBatchConfirmTitle'),
      onOk: () => handleBatchReprocess(),
    });
  }

  async function handleBatchReprocess() {
    const targets = batchTargets.value;
    const ignored = selectedRowKeys.value.length - targets.length;
    if (ignored > 0) {
      message.info(t('pages.ai.knowledge.batchIgnored', { count: ignored }));
    }
    if (targets.length === 0) {
      return;
    }
    batchSubmitting.value = true;
    try {
      const result = await aiKnowledgeCrossBatchReprocess(
        targets.map((row) => row.id),
        batchOcrMode.value === BatchOcrModeDefault
          ? undefined
          : (batchOcrMode.value as AiKnowledgeOcrMode),
      );
      showBatchResult(
        result.succeeded ?? 0,
        (result.failures ?? []).map((failure) => ({
          documentId: String(failure.documentId),
          reason: failure.reason,
        })),
        'pages.ai.knowledge.opsBatchResultTitle',
      );
      await reloadAfterSubmit();
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.batchReprocessFailed'),
      );
    } finally {
      batchSubmitting.value = false;
    }
  }

  function confirmBatchRemove() {
    if (batchRemoveTargets.value.length === 0) {
      message.warning(t('pages.ai.knowledge.opsBatchRemoveEmpty'));
      return;
    }
    Modal.confirm({
      content: t('pages.ai.knowledge.opsBatchRemoveConfirmContent', {
        count: batchRemoveTargets.value.length,
      }),
      okButtonProps: { danger: true },
      onOk: () => handleBatchRemove(),
    });
  }

  async function handleBatchRemove() {
    const targets = batchRemoveTargets.value;
    const ignored = selectedRowKeys.value.length - targets.length;
    if (ignored > 0) {
      message.info(t('pages.ai.knowledge.batchIgnored', { count: ignored }));
    }
    if (targets.length === 0) {
      return;
    }
    batchSubmitting.value = true;
    try {
      const result = await aiKnowledgeCrossBatchRemove(
        targets.map((row) => row.id),
      );
      showBatchResult(
        result.succeeded ?? 0,
        (result.failures ?? []).map((failure) => ({
          documentId: String(failure.documentId),
          reason: failure.reason,
        })),
        'pages.ai.knowledge.opsBatchRemoveResultTitle',
      );
      await reloadAfterSubmit();
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.batchRemoveFailed'),
      );
    } finally {
      batchSubmitting.value = false;
    }
  }

  return {
    batchRemoveTargets,
    batchTargets,
    confirmBatchRemove,
    confirmBatchReprocess,
    handleBatchRemove,
    handleBatchReprocess,
  };
}
