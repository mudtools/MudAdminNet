<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { computed, useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

const props = withDefaults(
  defineProps<{
    /** 任务分组选项（由任务列表全量数据派生） */
    groupOptions?: { label: string; value: string }[];
  }>(),
  { groupOptions: () => [] },
);

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const STATUS_OPTIONS = [
  { label: 'pages.monitor.scheduler.enum.running', value: 'running' },
  { label: 'pages.monitor.scheduler.enum.paused', value: 'paused' },
  { label: 'pages.monitor.scheduler.enum.manualOnly', value: 'manualOnly' },
  { label: 'pages.monitor.scheduler.enum.unregistered', value: 'unregistered' },
  { label: 'pages.monitor.scheduler.enum.triggerError', value: 'error' },
  {
    label: 'pages.monitor.scheduler.enum.triggerStateBlocked',
    value: 'blocked',
  },
  {
    label: 'pages.monitor.scheduler.enum.triggerStateComplete',
    value: 'complete',
  },
];

const fields = computed<SearchField[]>(() => [
  {
    label: 'pages.monitor.scheduler.job.group',
    name: 'group',
    options: props.groupOptions,
    placeholder: 'pages.monitor.scheduler.job.selectGroup',
    type: 'select',
  },
  {
    label: 'pages.monitor.scheduler.job.filterStatus',
    name: 'status',
    options: STATUS_OPTIONS,
    type: 'select',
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
    :keyword="{ placeholder: 'pages.monitor.scheduler.job.searchPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
