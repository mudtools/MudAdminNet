<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

import { enabledOptions, sourceTypeOptions } from './data';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

// 编码/名称/事件名已由关键词覆盖
const fields: SearchField[] = [
  {
    label: 'pages.workflow.trigger.source',
    name: 'sourceType',
    type: 'select',
    options: sourceTypeOptions,
  },
  {
    label: 'pages.common.status',
    name: 'enabled',
    type: 'select',
    options: enabledOptions,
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
