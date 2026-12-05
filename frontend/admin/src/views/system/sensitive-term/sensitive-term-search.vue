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
    label: 'pages.common.keyword',
    name: 'keyword',
    placeholder: 'pages.system.sensitiveTerm.keywordPlaceholder',
  },
  {
    label: 'pages.system.sensitiveTerm.term',
    name: 'term',
  },
  {
    label: 'pages.system.sensitiveTerm.alias',
    name: 'alias',
  },
  {
    label: 'pages.common.status',
    name: 'enabled',
    type: 'select',
    options: [
      { label: 'pages.common.enable', value: 'true' },
      { label: 'pages.common.disable', value: 'false' },
    ],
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
