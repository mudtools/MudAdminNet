<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { computed, useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const statusOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_STATUS),
);

const fields = computed<SearchField[]>(() => [
  {
    label: 'pages.ai.agentRun.filterJobId',
    name: 'jobId',
    placeholder: 'pages.ai.agentRun.filterJobIdPlaceholder',
    // 任务主键为雪花 ID 字符串，避免数字输入丢精度
    type: 'input',
  },
  {
    label: 'pages.ai.agentRun.filterStatus',
    name: 'status',
    options: statusOptions.value,
    type: 'select',
  },
  {
    label: 'pages.ai.agentRun.filterDate',
    name: 'runDate',
    type: 'dateRange',
  },
]);

const formRef = useTemplateRef<SearchFormInstance>('formRef');

function getValues() {
  return formRef.value?.getValues() ?? {};
}

function resetFields() {
  formRef.value?.resetFields();
}

function setValues(values: Record<string, any>) {
  formRef.value?.setValues(values);
}

defineExpose({ getValues, resetFields, setValues });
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
