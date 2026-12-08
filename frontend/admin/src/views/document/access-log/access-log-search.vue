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
    alwaysVisible: true,
    label: 'pages.document.accessLog.documentId',
    name: 'documentId',
    placeholder: 'pages.document.accessLog.exactMatch',
  },
  {
    alwaysVisible: true,
    label: 'pages.document.accessLog.userId',
    name: 'userId',
    placeholder: 'pages.document.accessLog.exactMatch',
  },
  {
    label: 'pages.document.accessLog.action',
    name: 'action',
    options: [
      { label: 'pages.document.accessLog.actionPreview', value: 'Preview' },
      { label: 'pages.document.accessLog.actionDownload', value: 'Download' },
      {
        label: 'pages.document.accessLog.actionSharePreview',
        value: 'SharePreview',
      },
      {
        label: 'pages.document.accessLog.actionShareDownload',
        value: 'ShareDownload',
      },
    ],
    type: 'select',
  },
  {
    label: 'pages.document.accessLog.timeRange',
    name: 'range',
    type: 'dateRange',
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
    :keyword="false"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
