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
    label: '委托范围',
    name: 'scopeType',
    type: 'select',
    options: scopeOptions,
  },
  { label: '状态', name: 'enabled', type: 'select', options: enabledOptions },
  {
    label: '备注',
    name: 'keyword',
    type: 'input',
    placeholder: '请输入备注关键字',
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
