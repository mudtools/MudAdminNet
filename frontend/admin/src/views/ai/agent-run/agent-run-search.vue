<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { AiAgentRunStatus } from '@mud/contracts/ai';

import { computed, useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { useI18n } from '@mud/ui/locales';

import { RUN_STATUS_TEXT_KEYS } from './data';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

const statusOptions = computed(() =>
  (Object.keys(RUN_STATUS_TEXT_KEYS) as AiAgentRunStatus[]).map((status) => ({
    label: t(RUN_STATUS_TEXT_KEYS[status] ?? status),
    value: status,
  })),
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
