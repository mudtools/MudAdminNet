<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import type { AutoTaskStatusKey } from './auto-task';

import { computed, useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';

import { AUTO_TASK_MESSAGE_NS as NS } from './auto-task';

const props = withDefaults(
  defineProps<{
    /** 智能体筛选项（由任务清单派生，含已删除智能体占位） */
    agentOptions?: { label: string; value: string }[];
  }>(),
  { agentOptions: () => [] },
);

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const STATUS_KEYS: AutoTaskStatusKey[] = [
  'enabled',
  'paused',
  'manual',
  'pending',
  'executorMissing',
];

/** 选项文案直接写 i18n key，由 SearchForm 统一翻译 */
const fields = computed<SearchField[]>(() => [
  {
    label: `${NS}.columnAgent`,
    name: 'agentId',
    options: props.agentOptions,
    placeholder: `${NS}.filterAgentAll`,
    type: 'select',
  },
  {
    label: `${NS}.columnStatus`,
    name: 'status',
    options: STATUS_KEYS.map((status) => ({
      label: `${NS}.status.${status}`,
      value: status,
    })),
    placeholder: `${NS}.filterStatusAll`,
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

function setValues(values: Record<string, any>) {
  formRef.value?.setValues(values);
}

defineExpose({ getValues, resetFields, setValues });
</script>

<template>
  <SearchForm
    ref="formRef"
    :fields="fields"
    :keyword="{ placeholder: 'pages.ai.agentRun.autoTask.searchPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
