<script setup lang="ts">
import type { AiKnowledgeOpsDocument } from '@/api/ai/knowledge/model';

import { computed } from 'vue';
import { useRouter } from 'vue-router';

import { useAccess } from '@/components/access';
import DocumentQueueTab from '@/views/ai-knowledge/documents/components/document-queue-tab.vue';
import { useDocumentQueue } from '@/views/ai-knowledge/documents/composables/use-document-queue';
import { useOpsLifecycle } from '@/views/ai-knowledge/documents/composables/use-ops-lifecycle';
import { useOpsSummary } from '@/views/ai-knowledge/documents/composables/use-ops-summary';
import { Button, Modal } from 'antdv-next';

defineOptions({ name: 'AiRunRecordsKnowledgeIndex' });

const router = useRouter();
const { hasAccessByCodes } = useAccess();

const hasReprocessAccess = hasAccessByCodes([
  'ai:knowledge:document:reprocess',
]);
const hasRemoveAccess = hasAccessByCodes(['ai:knowledge:document:remove']);

const { loadSummary, summary } = useOpsSummary({ hasReprocessAccess });

const {
  batchOcrMode,
  batchOcrModeOptions,
  batchRemoveTargets,
  batchResult,
  batchSubmitting,
  batchTargets,
  confirmBatchRemove,
  confirmBatchReprocess,
  confirmRemove,
  confirmReprocess,
  disposePolling,
  docQuery,
  handleCancel,
  handleDocumentReset,
  handleDocumentSearch,
  handleSelectionChange,
  handleTableChange,
  handleVisibilityChange,
  knowledgeOptions,
  loadDocuments,
  loadKnowledgeOptions,
  loading,
  pager,
  rows,
  selectedRowKeys,
} = useDocumentQueue({
  hasRemoveAccess,
  hasReprocessAccess,
  refreshSummary: () => loadSummary(),
});

const summaryFailedCount = computed(() => {
  const snapshot = summary.value;
  return snapshot ? snapshot.failed + snapshot.vectorFailed : 0;
});

function openWorkspace(row: AiKnowledgeOpsDocument) {
  router.push({
    path: '/ai-knowledge/workspace',
    query: { knowledgeId: String(row.knowledgeId) },
  });
}

useOpsLifecycle({
  disposePolling,
  loadAll: () =>
    Promise.all([loadSummary(), loadKnowledgeOptions(), loadDocuments()]),
  onVisibilityChange: handleVisibilityChange,
});
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <DocumentQueueTab
      v-model:batch-ocr-mode="batchOcrMode"
      v-model:only-failed="docQuery.onlyFailed"
      v-model:only-unreadable="docQuery.onlyUnreadable"
      :batch-ocr-mode-options="batchOcrModeOptions"
      :batch-remove-target-count="batchRemoveTargets.length"
      :batch-submitting="batchSubmitting"
      :batch-target-count="batchTargets.length"
      :has-reprocess-access="hasReprocessAccess"
      :has-remove-access="hasRemoveAccess"
      :knowledge-options="knowledgeOptions"
      :loading="loading"
      :pager="pager"
      :rows="rows"
      :selected-row-keys="selectedRowKeys"
      :summary-failed-count="summaryFailedCount"
      @search="handleDocumentSearch"
      @reset="handleDocumentReset"
      @cancel="handleCancel"
      @remove="confirmRemove"
      @open-workspace="openWorkspace"
      @reprocess="(row, mode) => confirmReprocess(row, mode)"
      @selection-change="handleSelectionChange"
      @change="handleTableChange"
      @batch-reprocess="confirmBatchReprocess"
      @batch-remove="confirmBatchRemove"
    />

    <Modal
      v-model:open="batchResult.open"
      :footer="null"
      :title="batchResult.title"
      width="32rem"
    >
      <div class="flex flex-col gap-3">
        <div>
          {{
            $t('pages.ai.knowledge.opsBatchSucceeded', {
              count: batchResult.succeeded,
            })
          }}
        </div>
        <div v-if="batchResult.failures.length > 0">
          <div class="text-muted-foreground mb-2 text-sm">
            {{ $t('pages.ai.knowledge.opsBatchFailedList') }}
          </div>
          <div class="flex max-h-64 flex-col gap-1 overflow-auto">
            <div
              v-for="failure in batchResult.failures"
              :key="failure.documentId"
              class="bg-muted/40 flex items-center justify-between gap-2 rounded px-2 py-1 text-xs"
            >
              <span class="font-mono">{{ failure.documentId }}</span>
              <span class="min-w-0 flex-1 truncate text-red-600">
                {{ failure.reason }}
              </span>
            </div>
          </div>
        </div>
        <Button class="self-end" @click="batchResult.open = false">
          {{ $t('pages.ai.knowledge.opsBatchClose') }}
        </Button>
      </div>
    </Modal>
  </div>
</template>
