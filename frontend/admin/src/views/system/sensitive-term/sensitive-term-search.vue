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
    label: '关键词',
    name: 'keyword',
    placeholder: '敏感词 / 别名 / 备注',
  },
  {
    label: '敏感词',
    name: 'term',
  },
  {
    label: '别名',
    name: 'alias',
  },
  {
    label: '状态',
    name: 'enabled',
    type: 'select',
    options: [
      { label: '启用', value: 'true' },
      { label: '停用', value: 'false' },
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
