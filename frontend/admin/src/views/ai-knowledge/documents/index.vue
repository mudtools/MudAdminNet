<script setup lang="ts">
import type { AiKnowledgeOpsDocument } from '@/api/ai/knowledge/model';

import type { SummaryChip } from './composables/use-ops-summary';

import { computed, onMounted, onUnmounted, ref } from 'vue';
import { useRouter } from 'vue-router';

import { aiKnowledgeRebuildAllIndexes } from '@/api/ai/knowledge';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { useI18n } from '@mud/ui/locales';
import { Button, message, Modal, TabPane, Tabs } from 'antdv-next';

import DeadLetterTab from './components/dead-letter-tab.vue';
import DocumentQueueTab from './components/document-queue-tab.vue';
import OpsPageHeader from './components/ops-page-header.vue';
import StatusSummaryChips from './components/status-summary-chips.vue';
import { useDeadLetterQueue } from './composables/use-dead-letter-queue';
import { useDocumentQueue } from './composables/use-document-queue';
import { useOpsSummary } from './composables/use-ops-summary';

defineOptions({ name: 'AiKnowledgeDocuments' });

const router = useRouter();
const { hasAccessByCodes } = useAccess();

/**
 * 行级能力位（CanReprocess/CanRemove/CanReset）只反映数据权限（EditBit），
 * 不含操作权限码，因此必须与权限码取与，否则缺码用户会看到可点按钮、提交才 403。
 */
const hasReprocessAccess = hasAccessByCodes([
  'ai:knowledge:document:reprocess',
]);
const hasRemoveAccess = hasAccessByCodes(['ai:knowledge:document:remove']);

type OpsTab = 'deadLetters' | 'documents';

const activeTab = ref<OpsTab>('documents');
const statusOpen = ref(false);
const refreshing = ref(false);

const { loadStatus, loadSummary, status, statusGroups, summary, summaryChips } =
  useOpsSummary({ hasReprocessAccess });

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

const {
  confirmResetDeadLetter,
  deadLoading,
  deadPager,
  deadRows,
  handleDeadLetterReset,
  handleDeadLetterSearch,
  handleDeadTableChange,
  loadDeadLetters,
} = useDeadLetterQueue({
  hasReprocessAccess,
  refreshSummary: () => loadSummary(),
});

const summaryFailedCount = computed(() => {
  const snapshot = summary.value;
  return snapshot ? snapshot.failed + snapshot.vectorFailed : 0;
});

function handleSummaryChip(chip: SummaryChip) {
  if (chip.action === 'filterFailed') {
    activeTab.value = 'documents';
    // 勾选开关变化已由 watch 触发查询；重复点击时兜底手动刷新一次。
    if (docQuery.onlyFailed) {
      pager.pageNum = 1;
      void loadDocuments();
    }
    docQuery.onlyFailed = true;
  } else if (chip.action === 'openDeadLetters') {
    // Tab 的 change 只由用户点击触发，程序化切换需自行拉取一次。
    activeTab.value = 'deadLetters';
    void loadDeadLetters();
  }
}

function openWorkspace(row: AiKnowledgeOpsDocument) {
  router.push({
    path: '/ai-knowledge/workspace',
    query: { knowledgeId: String(row.knowledgeId) },
  });
}

function handleTabChange(key: number | string) {
  activeTab.value = key as OpsTab;
  selectedRowKeys.value = [];
  if (activeTab.value === 'deadLetters') {
    void loadDeadLetters();
  }
}

async function refreshAll() {
  refreshing.value = true;
  try {
    await Promise.all([loadSummary(), loadStatus(), loadDocuments()]);
  } finally {
    refreshing.value = false;
  }
}

const rebuildSubmitting = ref(false);

function confirmRebuildAll() {
  const { t } = useI18n() as unknown as { t: (key: string) => string };
  Modal.confirm({
    content: t('pages.ai.knowledge.opsRebuildConfirmContent'),
    okText: t('pages.ai.knowledge.confirmModify'),
    title: t('pages.ai.knowledge.opsRebuildConfirmTitle'),
    onOk: () => handleRebuildAll(),
  });
}

async function handleRebuildAll() {
  const { t } = useI18n() as unknown as { t: (key: string) => string };
  rebuildSubmitting.value = true;
  try {
    const result = await aiKnowledgeRebuildAllIndexes();
    batchResult.succeeded = result.succeeded ?? 0;
    batchResult.failures = (result.failures ?? []).map((failure) => ({
      documentId: String(failure.documentId),
      reason: failure.reason,
    }));
    batchResult.title = t('pages.ai.knowledge.opsRebuildResultTitle');
    batchResult.open = true;
    await refreshAll();
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.batchReprocessFailed'),
    );
  } finally {
    rebuildSubmitting.value = false;
  }
}

onMounted(async () => {
  document.addEventListener('visibilitychange', handleVisibilityChange);
  await Promise.all([
    loadSummary(),
    loadStatus(),
    loadKnowledgeOptions(),
    loadDocuments(),
  ]);
});

onUnmounted(() => {
  document.removeEventListener('visibilitychange', handleVisibilityChange);
  disposePolling();
});
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full min-h-0 flex-col gap-3 overflow-hidden">
      <OpsPageHeader
        :can-rebuild="hasReprocessAccess"
        :refreshing="refreshing"
        :rebuild-loading="rebuildSubmitting"
        :status="status"
        :status-groups="statusGroups"
        :status-open="statusOpen"
        @toggle-status="statusOpen = !statusOpen"
        @rebuild="confirmRebuildAll"
        @refresh="refreshAll"
      />

      <StatusSummaryChips
        :chips="summaryChips"
        :total="summary?.total ?? null"
        @select="handleSummaryChip"
      />

      <!-- 文档队列 / 向量删除死信 -->
      <div class="card-box flex min-h-0 flex-1 flex-col overflow-hidden p-3">
        <Tabs
          v-model:active-key="activeTab"
          class="min-h-0 flex-1"
          @change="handleTabChange"
        >
          <TabPane
            key="documents"
            :tab="$t('pages.ai.knowledge.opsTabDocuments')"
          >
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
          </TabPane>

          <TabPane
            v-if="hasReprocessAccess"
            key="deadLetters"
            :tab="$t('pages.ai.knowledge.opsTabDeadLetters')"
          >
            <DeadLetterTab
              :dead-loading="deadLoading"
              :dead-pager="deadPager"
              :dead-rows="deadRows"
              :has-reprocess-access="hasReprocessAccess"
              :knowledge-options="knowledgeOptions"
              @search="handleDeadLetterSearch"
              @dead-reset="handleDeadLetterReset"
              @reset="confirmResetDeadLetter"
              @change="handleDeadTableChange"
            />
          </TabPane>
        </Tabs>
      </div>
    </div>

    <Modal
      v-model:open="batchResult.open"
      :title="batchResult.title"
      :footer="null"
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
  </Page>
</template>
<style lang="scss" scoped>
/**
 * antdv-next 的 Tabs 结构与 antd 5 不同：
 * `.ant-tabs-body-holder` → `.ant-tabs-body` → `.ant-tabs-content`（每个面板）三层默认都不承载高度，
 * 导致内部表格的高度链断裂——表体无法撑满、空态偏上、分页不贴底。
 * 这里补齐高度链（选择器带子代关系，可同时覆盖嵌套 Tabs），与工作台页保持一致。
 */
:deep(.ant-tabs > .ant-tabs-body-holder) {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

:deep(.ant-tabs > .ant-tabs-body-holder > .ant-tabs-body) {
  display: flex;
  flex: 1 1 auto;
  flex-direction: column;
  min-height: 0;
}

:deep(.ant-tabs > .ant-tabs-body-holder > .ant-tabs-body > .ant-tabs-content) {
  flex: 1 1 auto;
  min-height: 0;
  overflow: hidden;
}
</style>
