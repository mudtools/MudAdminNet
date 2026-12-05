<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { DictEnum } from '@mud/foundation';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  // 模块/操作人员/操作IP 已由关键词覆盖
  {
    label: 'pages.monitor.operlog.action',
    name: 'action',
    placeholder: 'pages.monitor.operlog.actionPlaceholder',
  },
  {
    label: 'pages.monitor.operlog.traceId',
    name: 'traceId',
    placeholder: 'W3C trace-id',
  },
  {
    label: 'pages.monitor.operlog.businessType',
    name: 'businessType',
    type: 'select',
    dict: DictEnum.SYS_OPER_TYPE,
  },
  {
    label: 'pages.common.status',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_COMMON_STATUS,
  },
  {
    label: 'pages.monitor.operlog.operTime',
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
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
