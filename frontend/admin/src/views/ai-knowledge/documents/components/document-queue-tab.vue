<script setup lang="ts">
import type {
  AiKnowledgeOcrMode,
  AiKnowledgeOpsDocument,
  AiKnowledgePreviewTarget,
} from '@/api/ai/knowledge/model';

import { h } from 'vue';

import { DeleteOutlined, SyncOutlined } from '@antdv-next/icons';
import { Alert, Button, Select } from 'antdv-next';

import DocumentQueueTable from './document-queue-table.vue';
import QueueSearch from './queue-search.vue';

defineProps<{
  batchOcrMode: string;
  batchOcrModeOptions: { label: string; value: string }[];
  batchRemoveTargetCount: number;
  batchSubmitting: boolean;
  batchTargetCount: number;
  hasRemoveAccess: boolean;
  hasReprocessAccess: boolean;
  knowledgeOptions: AiKnowledgePreviewTarget[];
  loading: boolean;
  onlyFailed: boolean;
  onlyUnreadable: boolean;
  pager: { pageNum: number; pageSize: number; total: number };
  rows: AiKnowledgeOpsDocument[];
  selectedRowKeys: string[];
  /** 文档失败 + 向量失败计数，用于「有失败」置顶告警 */
  summaryFailedCount: number;
}>();

const emit = defineEmits<{
  batchRemove: [];
  batchReprocess: [];
  cancel: [row: AiKnowledgeOpsDocument];
  change: [pagination: { current?: number; pageSize?: number }];
  openWorkspace: [row: AiKnowledgeOpsDocument];
  remove: [row: AiKnowledgeOpsDocument];
  reprocess: [row: AiKnowledgeOpsDocument, mode?: AiKnowledgeOcrMode];
  reset: [];
  search: [values: Record<string, unknown>];
  selectionChange: [keys: (number | string)[]];
  'update:batchOcrMode': [value: string];
  'update:onlyFailed': [value: boolean];
  'update:onlyUnreadable': [value: boolean];
}>();

function onBatchOcrModeChange(value: unknown) {
  emit('update:batchOcrMode', value as string);
}
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <QueueSearch
      :knowledge-options="knowledgeOptions"
      :only-failed="onlyFailed"
      :only-unreadable="onlyUnreadable"
      @update:only-failed="emit('update:onlyFailed', $event)"
      @update:only-unreadable="emit('update:onlyUnreadable', $event)"
      @reset="emit('reset')"
      @submit="emit('search', $event)"
    />

    <div class="flex shrink-0 flex-wrap items-center gap-2">
      <span class="text-muted-foreground text-sm">
        {{
          $t('pages.ai.knowledge.opsSelectedCount', {
            count: selectedRowKeys.length,
          })
        }}
      </span>
      <Select
        :value="batchOcrMode"
        class="w-56"
        :options="batchOcrModeOptions"
        @update:value="onBatchOcrModeChange"
      />
      <Button
        size="small"
        type="primary"
        :disabled="batchTargetCount === 0"
        :loading="batchSubmitting"
        :icon="h(SyncOutlined)"
        @click="emit('batchReprocess')"
      >
        {{ $t('pages.ai.knowledge.opsBatchSubmit') }}
      </Button>
      <Button
        size="small"
        danger
        :disabled="batchRemoveTargetCount === 0"
        :loading="batchSubmitting"
        :icon="h(DeleteOutlined)"
        @click="emit('batchRemove')"
      >
        {{ $t('pages.ai.knowledge.opsBatchRemove') }}
      </Button>
    </div>

    <Alert
      v-if="summaryFailedCount > 0"
      class="shrink-0"
      type="warning"
      show-icon
      :message="
        $t('pages.ai.knowledge.failedDocsAlert', {
          count: summaryFailedCount,
        })
      "
    />

    <DocumentQueueTable
      class="min-h-0 flex-1"
      :loading="loading"
      :rows="rows"
      :pager="pager"
      :selected-row-keys="selectedRowKeys"
      :has-reprocess-access="hasReprocessAccess"
      :has-remove-access="hasRemoveAccess"
      :no-knowledge="knowledgeOptions.length === 0"
      @cancel="emit('cancel', $event)"
      @remove="emit('remove', $event)"
      @open-workspace="emit('openWorkspace', $event)"
      @reprocess="(row, mode) => emit('reprocess', row, mode)"
      @selection-change="emit('selectionChange', $event)"
      @change="emit('change', $event)"
    />
  </div>
</template>
