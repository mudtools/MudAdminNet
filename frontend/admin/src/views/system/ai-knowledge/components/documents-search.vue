<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

/**
 * 处理阶段是唯一的结构化筛选维度（`all` 表示不过滤）。
 * 选项文案直接写 i18n key，由 SearchForm 统一翻译。
 */
const fields: SearchField[] = [
  {
    allowClear: false,
    defaultValue: 'all',
    label: 'pages.system.aiKnowledge.columnStage',
    name: 'stage',
    options: [
      { label: 'pages.system.aiKnowledge.filterStageAll', value: 'all' },
      {
        label: 'pages.system.aiKnowledge.filterStagePending',
        value: 'pending',
      },
      {
        label: 'pages.system.aiKnowledge.filterStageProcessing',
        value: 'processing',
      },
      { label: 'pages.system.aiKnowledge.filterStageReady', value: 'ready' },
      { label: 'pages.system.aiKnowledge.filterStageFailed', value: 'failed' },
      {
        label: 'pages.system.aiKnowledge.filterStageCancelled',
        value: 'cancelled',
      },
      {
        label: 'pages.system.aiKnowledge.filterOnlyFailed',
        value: 'onlyFailed',
      },
    ],
    type: 'select',
  },
];

const formRef = useTemplateRef<SearchFormInstance>('formRef');

function getValues() {
  return formRef.value?.getValues() ?? {};
}

function resetFields() {
  formRef.value?.resetFields();
}

defineExpose({ getValues, resetFields });
</script>

<template>
  <SearchForm
    ref="formRef"
    :fields="fields"
    :keyword="{ label: 'pages.system.aiKnowledge.filterKeyword' }"
    variant="plain"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
