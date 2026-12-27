<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';

import { useTemplateRef } from 'vue';

import { SearchForm } from '@/components/table';
import { CLIENT_PLATFORM_OPTIONS } from '@/utils/client-platform';
import { DictEnum } from '@mud/foundation';

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const fields: SearchField[] = [
  // 模块/操作人员/操作 IP/URL 已由关键词覆盖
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
    label: 'pages.monitor.operlog.status',
    name: 'status',
    type: 'select',
    dict: DictEnum.SYS_COMMON_STATUS,
  },
  {
    label: 'pages.monitor.operlog.sourceTerminal',
    name: 'clientKey',
    type: 'select',
    options: CLIENT_PLATFORM_OPTIONS,
  },
  {
    label: 'pages.monitor.operlog.deviceType',
    name: 'deviceType',
    type: 'select',
    dict: DictEnum.SYS_DEVICE_TYPE,
  },
  {
    label: 'pages.monitor.operlog.operTime',
    name: 'operTime',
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
    :keyword="{ placeholder: 'pages.monitor.operlog.keywordPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
