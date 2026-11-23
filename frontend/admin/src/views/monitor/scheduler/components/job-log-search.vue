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
  { label: '任务名称', name: 'jobName' },
  { label: '任务分组', name: 'jobGroup', placeholder: '精确匹配' },
  { label: '执行器', name: 'executorName', placeholder: '精确匹配' },
  {
    label: '执行状态',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_COMMON_STATUS,
  },
  {
    label: '开始时间',
    name: 'startTime',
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

defineExpose({
  getValues,
  resetFields,
  /** 外部带入任务名筛选（调度中心「任务」或「概览-失败 Top5」跳转） */
  setJobName: (value?: string) => formRef.value?.setValues({ jobName: value }),
});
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
