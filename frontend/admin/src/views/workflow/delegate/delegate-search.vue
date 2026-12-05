<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

import { enabledOptions, scopeOptions } from './data';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  {
    label: 'pages.workflow.delegate.scope',
    name: 'scopeType',
    type: 'select',
    options: scopeOptions,
  },
  {
    label: 'pages.common.status',
    name: 'enabled',
    type: 'select',
    options: enabledOptions,
  },
  {
    label: 'pages.workflow.delegate.remark',
    name: 'keyword',
    type: 'input',
    placeholder: 'pages.workflow.delegate.keywordPlaceholder',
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
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
