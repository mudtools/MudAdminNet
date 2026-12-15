<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  {
    label: 'pages.ai.tool.source',
    name: 'source',
    options: [
      { label: 'pages.ai.tool.sourceBuiltin', value: 'builtin' },
      { label: 'pages.ai.tool.sourceBusiness', value: 'business' },
      { label: 'pages.ai.tool.sourceMcp', value: 'mcp' },
    ],
    type: 'select',
  },
  {
    label: 'pages.ai.tool.type',
    name: 'requiresGrant',
    options: [
      { label: 'pages.ai.tool.grantRequired', value: 'true' },
      { label: 'pages.ai.tool.builtin', value: 'false' },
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
    :keyword="{ placeholder: 'pages.ai.tool.keywordPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
