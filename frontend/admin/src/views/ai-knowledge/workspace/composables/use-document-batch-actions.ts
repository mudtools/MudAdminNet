import type { AiKnowledgeDocument } from '@/api/ai/knowledge/model';
import type { ID } from '@/api/common';

import type { ComputedRef, Ref } from 'vue';

import { computed } from 'vue';

import {
  aiKnowledgeBatchRemove,
  aiKnowledgeBatchReprocess,
} from '@/api/ai/knowledge';
import { useI18n } from '@mud/ui/locales';
import { message, Modal } from 'antdv-next';

import { pickReprocessableDocuments } from '../../utils/helpers';

export interface DocumentBatchActionsDeps {
  knowledgeId: Ref<ID>;
  onChanged: () => void;
  refresh: () => void;
  reload: () => void;
  selectedRows: Ref<AiKnowledgeDocument[]>;
}

/** 批量重索引 / 删除：只对可召回行生效，忽略项明确提示 */
export function useDocumentBatchActions(deps: DocumentBatchActionsDeps) {
  const { t } = useI18n() as unknown as {
    t: (key: string, params?: Record<string, unknown>) => string;
  };
  const { knowledgeId, onChanged, refresh, reload, selectedRows } = deps;

  /** 批量重索引只对「可召回 / 解析失败」行生效，其余忽略并提示 */
  const reprocessables: ComputedRef<AiKnowledgeDocument[]> = computed(() =>
    pickReprocessableDocuments(selectedRows.value),
  );

  function showBatchResult(
    succeeded: number,
    failures: { documentId: ID; reason: string }[],
  ) {
    const summary = t('pages.ai.knowledge.batchResult', {
      failed: failures.length,
      succeeded,
    });
    if (failures.length === 0) {
      message.success(summary);
      return;
    }
    Modal.warning({
      // 弹窗正文不解析换行，用分号连成一行，避免明细挤在一起
      content: failures
        .map((failure) => `${failure.documentId}：${failure.reason}`)
        .join('；'),
      title: summary,
    });
  }

  function handleBatchReprocess() {
    const targets = reprocessables.value;
    const ignored = selectedRows.value.length - targets.length;
    if (ignored > 0) {
      message.info(t('pages.ai.knowledge.batchIgnored', { count: ignored }));
    }
    if (targets.length === 0) {
      return;
    }
    // 与单条重新索引一致：批量重索引前二次确认，避免误触重置大量分段。
    Modal.confirm({
      content: t('pages.ai.knowledge.batchReprocessConfirm'),
      onOk: async () => {
        try {
          const result = await aiKnowledgeBatchReprocess(
            knowledgeId.value,
            targets.map((row) => row.id),
          );
          showBatchResult(result.succeeded, result.failures ?? []);
          refresh();
          onChanged();
        } catch (caught) {
          message.error(
            caught instanceof Error
              ? caught.message
              : t('pages.ai.knowledge.batchReprocessFailed'),
          );
        }
      },
      title: t('pages.ai.knowledge.batchReprocess'),
    });
  }

  function handleBatchRemove() {
    const targets = selectedRows.value;
    if (targets.length === 0) {
      return;
    }
    Modal.confirm({
      content: t('pages.ai.knowledge.batchRemoveConfirm', {
        count: targets.length,
      }),
      onOk: async () => {
        try {
          const result = await aiKnowledgeBatchRemove(
            knowledgeId.value,
            targets.map((row) => row.id),
          );
          showBatchResult(result.succeeded, result.failures ?? []);
          reload();
          onChanged();
        } catch (caught) {
          message.error(
            caught instanceof Error
              ? caught.message
              : t('pages.ai.knowledge.batchRemoveFailed'),
          );
        }
      },
      title: t('pages.ai.knowledge.batchRemove'),
    });
  }

  return { handleBatchRemove, handleBatchReprocess, reprocessables };
}

export type DocumentBatchActions = ReturnType<typeof useDocumentBatchActions>;
