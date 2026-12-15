<script setup lang="ts">
import type { AiKnowledgePreviewTarget } from '@/api/ai/knowledge/model';
import type { SearchField } from '@/components/table';

import { computed } from 'vue';

import { SearchForm } from '@/components/table';
import { useI18n } from '@mud/ui/locales';
import { Checkbox } from 'antdv-next';

import {
  ocrFailureKindOptions,
  ocrModeOptions,
  statusOptions,
  vectorSyncOptions,
} from '../data';

const props = defineProps<{
  /** 知识库筛选候选（与页面共享同一份预览目标数据）。 */
  knowledgeOptions: AiKnowledgePreviewTarget[];
}>();

const emit = defineEmits<{
  reset: [];
  submit: [values: Record<string, unknown>];
}>();
// 「仅看失败 / 仅看有不可读页」是常用开关，放工具栏首行并双向绑定到页面查询条件。
const onlyFailed = defineModel<boolean>('onlyFailed', { default: false });
const onlyUnreadable = defineModel<boolean>('onlyUnreadable', {
  default: false,
});

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 高级筛选字段：选项文案写 i18n 键，由 SearchForm 统一翻译。 */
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
  {
    allowClear: true,
    label: 'pages.ai.knowledge.columnStage',
    name: 'status',
    options: statusOptions,
    placeholder: 'pages.ai.knowledge.filterStageAll',
    type: 'select',
  },
  {
    allowClear: true,
    label: 'pages.ai.knowledge.filterVectorStatus',
    name: 'vectorSyncStatus',
    options: vectorSyncOptions,
    placeholder: 'pages.ai.knowledge.filterVectorAll',
    type: 'select',
  },
  {
    allowClear: true,
    label: 'pages.ai.knowledge.filterOcrMode',
    name: 'ocrMode',
    options: ocrModeOptions,
    type: 'select',
  },
  {
    allowClear: true,
    label: 'pages.ai.knowledge.filterOcrFailureKind',
    name: 'ocrFailureKind',
    options: ocrFailureKindOptions,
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
  >
    <template #toolbar>
      <Checkbox v-model:checked="onlyFailed">
        {{ t('pages.ai.knowledge.filterOnlyFailed') }}
      </Checkbox>
      <Checkbox v-model:checked="onlyUnreadable">
        {{ t('pages.ai.knowledge.opsOnlyUnreadable') }}
      </Checkbox>
    </template>
  </SearchForm>
</template>
