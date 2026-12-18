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
    type: 'number',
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
