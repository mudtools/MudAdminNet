<script setup lang="ts">
import type { AiKnowledgePreviewTarget } from '@/api/ai/knowledge/model';
import type { SearchField } from '@/components/table';

import { computed } from 'vue';

import { SearchForm } from '@/components/table';

const props = defineProps<{
  knowledgeOptions: AiKnowledgePreviewTarget[];
}>();

const emit = defineEmits<{
  reset: [];
  submit: [values: Record<string, unknown>];
}>();

/** 死信仅有知识库一个结构化筛选。 */
const fields = computed<SearchField[]>(() => [
  {
    allowClear: true,
    label: 'pages.ai.knowledge.filterKnowledge',
    name: 'knowledgeId',
    options: props.knowledgeOptions.map((item) => ({
      label: item.name,
      // 知识库 ID 是雪花主键，必须保持字符串，Number() 会丢精度导致筛选命中不到数据
      value: String(item.id),
    })),
    placeholder: 'pages.ai.knowledge.filterKnowledgeAll',
    type: 'select',
  },
]);
</script>

<template>
  <SearchForm
    :fields="fields"
    :keyword="{ placeholder: 'pages.ai.knowledge.opsFilterKeyword' }"
    class="shrink-0"
    variant="plain"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  />
</template>
