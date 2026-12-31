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
  { label: 'pages.monitor.scheduler.log.jobName', name: 'jobName' },
  // 执行器已由关键词覆盖；任务分组为精确匹配，关键词无法替代
  {
    label: 'pages.monitor.scheduler.log.jobGroup',
    name: 'jobGroup',
    placeholder: 'pages.monitor.scheduler.log.exactMatch',
  },
  {
    label: 'pages.monitor.scheduler.log.executionStatus',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_COMMON_STATUS,
  },
  {
    label: 'pages.monitor.scheduler.log.logType',
    name: 'logType',
    type: 'select',
    options: [
      {
        label: 'pages.monitor.scheduler.enum.logTypeExecution',
        value: 'execution',
      },
      {
        label: 'pages.monitor.scheduler.enum.logTypeMisfire',
        value: 'misfire',
      },
    ],
  },
  {
    label: 'pages.monitor.scheduler.log.startTime',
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
  /** 外部带入任务预筛（任务名 + 分组，来自「任务」或「概览-失败 Top5」下钻） */
  setJobFilter: (filter?: { jobGroup?: string; jobName?: string }) =>
    formRef.value?.setValues({
      jobGroup: filter?.jobGroup ?? undefined,
      jobName: filter?.jobName ?? undefined,
    }),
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
