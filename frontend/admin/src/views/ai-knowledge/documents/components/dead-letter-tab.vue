<script setup lang="ts">
import type {
  AiKnowledgePreviewTarget,
  AiKnowledgeVectorDelete,
} from '@/api/ai/knowledge/model';

import { Alert } from 'antdv-next';

import DeadLetterSearch from './dead-letter-search.vue';
import DeadLetterTable from './dead-letter-table.vue';

defineProps<{
  deadLoading: boolean;
  deadPager: { pageNum: number; pageSize: number; total: number };
  deadRows: AiKnowledgeVectorDelete[];
  hasReprocessAccess: boolean;
  knowledgeOptions: AiKnowledgePreviewTarget[];
}>();

const emit = defineEmits<{
  change: [pagination: { current?: number; pageSize?: number }];
  deadReset: [];
  reset: [row: AiKnowledgeVectorDelete];
  search: [values: Record<string, unknown>];
}>();
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3">
    <Alert
      class="shrink-0"
      type="info"
      show-icon
      :message="$t('pages.ai.knowledge.deadLetterHint')"
    />
    <DeadLetterSearch
      :knowledge-options="knowledgeOptions"
      @reset="emit('deadReset')"
      @submit="emit('search', $event)"
    />

    <DeadLetterTable
      class="min-h-0 flex-1"
      :loading="deadLoading"
      :rows="deadRows"
      :pager="deadPager"
      :has-reprocess-access="hasReprocessAccess"
      @reset="emit('reset', $event)"
      @change="emit('change', $event)"
    />
  </div>
</template>
