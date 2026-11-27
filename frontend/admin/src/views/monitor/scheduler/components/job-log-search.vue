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
  { label: '任务名称', name: 'jobName' },
  // 执行器已由关键词覆盖；任务分组为精确匹配，关键词无法替代
  { label: '任务分组', name: 'jobGroup', placeholder: '精确匹配' },
  {
    label: '执行状态',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_COMMON_STATUS,
  },
  {
    label: '日志类型',
    name: 'logType',
    type: 'select',
    options: [
      { label: '执行', value: 'execution' },
      { label: 'misfire 补偿', value: 'misfire' },
    ],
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
