<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

/** 类型 + 状态筛选：label/option 均写 i18n 键，SearchForm 运行期统一翻译。 */
const fields: SearchField[] = [
  {
    allowClear: true,
    alwaysVisible: true,
    label: 'pages.ai.memory.typeLabel',
    name: 'memoryType',
    options: [
      { label: 'pages.ai.memory.typePreference', value: 'preference' },
      { label: 'pages.ai.memory.typeFact', value: 'fact' },
      { label: 'pages.ai.memory.typeTask', value: 'task' },
      { label: 'pages.ai.memory.typeOther', value: 'other' },
    ],
    type: 'select',
  },
  {
    allowClear: true,
    alwaysVisible: true,
    label: 'pages.ai.memory.columnStatus',
    name: 'status',
    options: [
      { label: 'pages.ai.memory.statusActive', value: 'active' },
      { label: 'pages.ai.memory.statusExpired', value: 'expired' },
      { label: 'pages.ai.memory.statusDisabled', value: 'disabled' },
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
    :keyword="{ placeholder: 'pages.ai.memory.keywordPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
