<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { DictEnum } from '@/constants';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  { label: '系统模块', name: 'title' },
  { label: '操作人员', name: 'operName' },
  {
    label: '操作类型',
    name: 'businessType',
    type: 'select',
    dict: DictEnum.SYS_OPER_TYPE,
  },
  { label: '操作IP', name: 'operIp' },
  {
    label: '状态',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_COMMON_STATUS,
  },
  {
    label: '操作时间',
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
