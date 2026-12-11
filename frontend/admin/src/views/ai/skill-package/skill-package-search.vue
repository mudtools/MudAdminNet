<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

/** 技能包筛选：名称关键字 + 状态 + 创建时间区间（dayRange → params[beginTime]/[endTime]） */
const fields: SearchField[] = [
  {
    allowClear: true,
    alwaysVisible: true,
    label: 'pages.ai.skillPackage.columnStatus',
    name: 'status',
    options: [
      { label: 'pages.ai.skillPackage.statusEnabled', value: '0' },
      { label: 'pages.ai.skillPackage.statusDisabled', value: '1' },
    ],
    type: 'select',
  },
  {
    allowClear: true,
    alwaysVisible: true,
    label: 'pages.ai.skillPackage.columnCreateTime',
    name: 'createTime',
    type: 'dateRange',
    transform: 'dayRange',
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
    :keyword="{ placeholder: 'pages.ai.skillPackage.keywordPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
