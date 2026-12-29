<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, unknown>];
}>();

const fields: SearchField[] = [
  {
    label: 'pages.ai.knowledge.nameLabel',
    name: 'name',
    type: 'input',
  },
  {
    label: 'pages.common.status',
    name: 'status',
    options: [
      { label: 'pages.ai.knowledge.enabled', value: '0' },
      { label: 'pages.ai.knowledge.disabled', value: '1' },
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
    :keyword="{ placeholder: 'pages.ai.knowledge.keywordPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
